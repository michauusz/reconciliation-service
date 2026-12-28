using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.Application.Runs.GetRun;
using Reconciliation.DataGenerator;
using Reconciliation.Domain.Runs;
using Reconciliation.IntegrationTests.Setup;

namespace Reconciliation.IntegrationTests;

/// <summary>From the request to the results: API, SQL Server, outbox, RabbitMQ and worker together.</summary>
public sealed class FullFlowTests(Containers containers) : IntegrationTest(containers)
{
    private readonly Dataset _dataset = DatasetGenerator.Generate(supplierCount: 5, orderCount: 300, seed: 1);

    [Fact]
    public async Task Requested_run_completes_with_the_results_that_the_data_must_give()
    {
        await App.SaveAsync(_dataset);
        await App.StartWorkerAsync();

        var runId = await App.RequestRunAsync();
        var run = await App.WaitForEndAsync(runId);

        ShouldBeCorrect(run);
        run.Progress.Should().Be(100);
        run.FinishedAt.Should().BeOnOrAfter(run.StartedAt!.Value);
        await ShouldHaveOneResultPerDocumentAsync(runId);
    }

    [Fact]
    public async Task Request_is_accepted_while_no_worker_runs_and_done_later()
    {
        await App.SaveAsync(_dataset);

        var runId = await App.RequestRunAsync();
        (await App.GetRunAsync(runId)).Status.Should().Be(RunStatus.Pending);
        await App.StartWorkerAsync();

        ShouldBeCorrect(await App.WaitForEndAsync(runId));
    }

    [Fact]
    public async Task Repeated_messages_do_not_repeat_results()
    {
        await App.SaveAsync(_dataset);
        var firstWorker = await App.StartWorkerAsync(("BatchSize", "1"));
        var secondWorker = await App.StartWorkerAsync(("BatchSize", "1"));
        var runId = await App.RequestRunAsync();

        await TestSystem.WaitUntilAsync("the run has started", async () => (await App.GetRunAsync(runId)).Progress > 0);
        await App.PublishAsync(runId);
        await App.PublishAsync(runId);
        await TestSystem.WaitUntilAsync("a repeat arrives during the run", () => WorkersLogged("held by another worker"));
        var run = await App.WaitForEndAsync(runId);
        await TestSystem.WaitUntilAsync("a repeat arrives after the run", () => WorkersLogged("the message was a repeat"));

        ShouldBeCorrect(run);
        await ShouldHaveOneResultPerDocumentAsync(runId);
        (await App.GetRunAsync(runId)).Should().BeEquivalentTo(run, "a finished run never changes");

        Task<bool> WorkersLogged(string text) => Task.FromResult(firstWorker.Log.Concat(secondWorker.Log).Any(l => l.Contains(text)));
    }

    /// <summary>
    /// READ_COMMITTED_SNAPSHOT is off by default in SQL Server and on in Azure SQL. It changes how readers and writers
    /// see each other, so the locks of the outbox must work with both.
    /// </summary>
    [Theory]
    [InlineData("OFF")]
    [InlineData("ON")]
    public async Task Several_workers_share_the_runs_and_publish_every_message_once(string readCommittedSnapshot)
    {
        await using (var db = App.OpenDatabase())
        {
            var name = db.Database.GetDbConnection().Database;
#pragma warning disable EF1002 // both values come from this test
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT {readCommittedSnapshot} WITH ROLLBACK IMMEDIATE", Token);
#pragma warning restore EF1002
        }

        await App.SaveAsync(_dataset);
        var runIds = new List<Guid>();
        for (var i = 0; i < 12; i++)
        {
            runIds.Add(await App.RequestRunAsync());
        }

        var workers = new[] { await App.StartWorkerAsync(), await App.StartWorkerAsync(), await App.StartWorkerAsync() };

        foreach (var runId in runIds)
        {
            ShouldBeCorrect(await App.WaitForEndAsync(runId));
        }

        // The log line comes after the commit. If two workers sent the same message, the slower one would find no row to delete.
        var log = workers.SelectMany(w => w.Log).ToList();
        log.Count(l => l.Contains("Published outbox message")).Should().Be(runIds.Count);
        log.Should().NotContain(l => l.Contains("expected to affect 1 row(s)"), "nobody else may have deleted the message");
        await using var saved = App.OpenDatabase();
        (await saved.OutboxMessages.CountAsync(Token)).Should().Be(0);
    }

    [Fact]
    public async Task Message_that_another_worker_is_publishing_is_skipped()
    {
        var (first, second) = (await App.RequestRunAsync(), await App.RequestRunAsync());
        await using var otherWorker = App.OpenDatabase();
        await using var transaction = await otherWorker.Database.BeginTransactionAsync(Token);
        await otherWorker.OutboxMessages
            .FromSql($"SELECT TOP (1) * FROM OutboxMessages WITH (UPDLOCK, ROWLOCK) ORDER BY Id")
            .ToListAsync(Token);

        await App.StartWorkerAsync();

        (await App.WaitForEndAsync(second)).Status.Should().Be(RunStatus.Completed);
        (await App.GetRunAsync(first)).Status.Should().Be(RunStatus.Pending);

        await transaction.RollbackAsync(Token); // the other worker broke before it could publish
        (await App.WaitForEndAsync(first)).Status.Should().Be(RunStatus.Completed);
    }

    private void ShouldBeCorrect(RunDetails run)
    {
        run.Status.Should().Be(RunStatus.Completed);
        run.Counts.Should().Be(new RunCounts(
            _dataset.ExpectedResults[ResultStatus.Matched],
            _dataset.ExpectedResults[ResultStatus.AmountMismatch],
            _dataset.ExpectedResults[ResultStatus.MissingOrder],
            _dataset.ExpectedResults[ResultStatus.MissingInvoice],
            _dataset.ExpectedResults[ResultStatus.Duplicate],
            _dataset.ExpectedResults[ResultStatus.CurrencyMismatch]));
    }

    // The counters could be right by accident, so this looks at the saved results.
    private async Task ShouldHaveOneResultPerDocumentAsync(Guid runId)
    {
        var results = await App.GetAllResultsAsync(runId);
        var invoiced = _dataset.Invoices.Select(i => (i.SupplierId, i.PurchaseOrderNumber)).ToHashSet();

        results.Where(r => r.InvoiceId is not null).Select(r => r.InvoiceId!.Value)
            .Should().BeEquivalentTo(_dataset.Invoices.Select(i => i.Id));
        results.Where(r => r.InvoiceId is null).Select(r => r.PurchaseOrderId!.Value)
            .Should().BeEquivalentTo(_dataset.Orders.Where(o => !invoiced.Contains((o.SupplierId, o.Number))).Select(o => o.Id));
        results.CountBy(r => r.Status).Should().BeEquivalentTo(_dataset.ExpectedResults);
    }
}
