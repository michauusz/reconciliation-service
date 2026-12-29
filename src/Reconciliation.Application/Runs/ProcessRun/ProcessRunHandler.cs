using MediatR;
using Microsoft.Extensions.Options;
using Reconciliation.Application.Common;
using Reconciliation.Application.Documents;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Matching.Rules;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.ProcessRun;

/// <summary>
/// Matches the documents of a run in batches. Results, counters, progress and the renewed lease of a batch are
/// saved in one transaction, so the saved results are also the checkpoint: the next attempt skips them.
/// </summary>
public sealed class ProcessRunHandler(
    IReconciliationRunRepository runs,
    IDocumentReader documents,
    InvoiceMatcher matcher,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider)
    : IRequestHandler<ProcessRunCommand, ProcessRunOutcome>
{
    private readonly ReconciliationOptions _options = options.Value;
    private readonly MissingInvoiceRule _missingInvoiceRule = new();

    public async Task<ProcessRunOutcome> Handle(ProcessRunCommand command, CancellationToken cancellationToken)
    {
        if (await runs.FindAsync(command.RunId, cancellationToken) is not { } run)
        {
            return ProcessRunOutcome.RunNotFound;
        }

        if (run.IsFinished)
        {
            return ProcessRunOutcome.AlreadyFinished;
        }

        if (run.IsLeased(timeProvider.GetUtcNow()))
        {
            return ProcessRunOutcome.HeldByAnotherWorker;
        }

        try
        {
            run.Start(command.LeaseId, timeProvider.GetUtcNow(), _options.LeaseDuration);

            // Start counts a crash of the last worker. A run that kills every worker must stop somewhere too.
            if (run.FailedAttempts >= _options.MaxFailedAttempts)
            {
                run.Fail(FailureReasons.TooManyAttempts(run.FailedAttempts), timeProvider.GetUtcNow());
                await runs.SaveChangesAsync(cancellationToken);
                return ProcessRunOutcome.GaveUp;
            }

            await runs.SaveChangesAsync(cancellationToken);
            await ReconcileAsync(run, cancellationToken);
            return ProcessRunOutcome.Completed;
        }
        catch (ConcurrencyException)
        {
            // Two workers started the run at once, or this one was so slow that its lease ran out.
            // The other worker continues after the last saved batch; the batch we were saving is discarded.
            return ProcessRunOutcome.HeldByAnotherWorker;
        }
    }

    private async Task ReconcileAsync(ReconciliationRun run, CancellationToken cancellationToken)
    {
        // The orders first. An invoice that arrives between the two reads then gets a result, and its order one too many.
        // The other way round neither would have one, and the run would complete without a word about them.
        var orderIds = await documents.GetUnprocessedOrderIdsWithoutInvoiceAsync(run, cancellationToken);
        var invoiceIds = await documents.GetUnprocessedInvoiceIdsAsync(run, cancellationToken);
        var duplicateIds = DuplicateInvoiceDetector.FindDuplicateIds(
            await documents.GetPossibleDuplicatesAsync(run, cancellationToken));

        var total = run.TotalResults + invoiceIds.Count + orderIds.Count;

        foreach (var batch in invoiceIds.Chunk(_options.BatchSize))
        {
            await SaveBatchAsync(run, await MatchInvoicesAsync(run, batch, duplicateIds, cancellationToken), total, cancellationToken);
        }

        foreach (var batch in orderIds.Chunk(_options.BatchSize))
        {
            await SaveBatchAsync(run, await ReportMissingInvoicesAsync(run, batch, cancellationToken), total, cancellationToken);
        }

        // Counts results, not batches: a document can disappear on the way. The run is then tried again instead of
        // reporting an incomplete success. The progress cannot tell, because it never goes down between attempts.
        if (run.TotalResults != total)
        {
            throw new InvalidOperationException($"Run {run.Id} has {run.TotalResults} results for {total} documents.");
        }

        run.ReportProgress(run.TotalResults, total); // for a period without documents, which has no batches
        run.Complete(timeProvider.GetUtcNow());
        await runs.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<ReconciliationResult>> MatchInvoicesAsync(
        ReconciliationRun run, Guid[] invoiceIds, IReadOnlySet<Guid> duplicateIds, CancellationToken cancellationToken)
    {
        var invoices = await documents.GetInvoicesAsync(invoiceIds, cancellationToken);
        var numbers = invoices.Select(i => i.PurchaseOrderNumber).OfType<string>().Distinct().ToList();
        var orders = (await documents.GetOrdersByNumberAsync(numbers, cancellationToken)).ToDictionary(o => o.Number);

        return invoices
            .Select(invoice =>
            {
                var order = invoice.PurchaseOrderNumber is { } number ? orders.GetValueOrDefault(number) : null;
                var outcome = matcher.Match(new InvoiceMatchContext(invoice, order, duplicateIds.Contains(invoice.Id)));
                return ReconciliationResult.ForInvoice(run.Id, invoice, order, outcome);
            })
            .ToList();
    }

    private async Task<List<ReconciliationResult>> ReportMissingInvoicesAsync(
        ReconciliationRun run, Guid[] orderIds, CancellationToken cancellationToken)
    {
        var orders = await documents.GetOrdersAsync(orderIds, cancellationToken);

        return orders
            .Select(order => ReconciliationResult.ForOrderWithoutInvoice(run.Id, order, _missingInvoiceRule.Evaluate(order)))
            .ToList();
    }

    private async Task SaveBatchAsync(
        ReconciliationRun run, List<ReconciliationResult> results, int total, CancellationToken cancellationToken)
    {
        runs.AddResults(results);
        run.RecordResults(results.ConvertAll(r => r.Status));
        run.ReportProgress(run.TotalResults, total);
        run.RenewLease(timeProvider.GetUtcNow(), _options.LeaseDuration);
        await runs.SaveChangesAsync(cancellationToken);
    }
}
