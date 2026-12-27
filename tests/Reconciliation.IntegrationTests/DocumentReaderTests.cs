using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reconciliation.Application;
using Reconciliation.Application.Common;
using Reconciliation.Application.Documents;
using Reconciliation.Application.Runs;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;
using Reconciliation.Infrastructure;
using Reconciliation.IntegrationTests.Setup;
using static Reconciliation.IntegrationTests.Setup.Documents;

namespace Reconciliation.IntegrationTests;

/// <summary>The SQL behind a run: which documents it finds, and what happens when two workers save the same run.</summary>
public sealed class DocumentReaderTests(Containers containers) : IntegrationTest(containers)
{
    private readonly Supplier _supplier = Supplier();
    private readonly Supplier _other = Supplier("Other supplier");
    private readonly ReconciliationRun _march = Run();

    [Fact]
    public async Task Period_includes_its_first_and_last_day()
    {
        var first = Invoice("INV-2", _supplier, March1);
        var last = Invoice("INV-3", _supplier, March31);
        await App.SaveAsync(_supplier, Invoice("INV-1", _supplier, March1.AddDays(-1)), last, first, Invoice("INV-4", _supplier, March31.AddDays(1)));

        var ids = await ReadAsync(documents => documents.GetUnprocessedInvoiceIdsAsync(_march, Token));

        ids.Should().Equal([first.Id, last.Id], "they are processed by date");
    }

    [Fact]
    public async Task Order_is_missing_its_invoice_only_if_the_same_supplier_never_sent_one()
    {
        var never = Order("PO-1", _supplier, March31);
        var byAnotherSupplier = Order("PO-3", _supplier, March31);
        var onlySimilar = Order("PO-STRASSE", _supplier, March31);
        await App.SaveAsync(
            _supplier,
            _other,
            never,
            Order("PO-2", _supplier, March31),
            Invoice("INV-1", _supplier, March31.AddDays(2), order: "PO-2"), // invoiced in the next period
            byAnotherSupplier,
            Invoice("INV-2", _other, March31, order: "PO-3"),
            onlySimilar,
            Invoice("INV-3", _supplier, March31, order: "PO-STRAßE"), // the usual collation of SQL Server says they are equal
            Order("PO-4", _supplier, March31),
            Invoice("INV-4", _supplier, March31, order: "po-4"),
            Order("PO-5", _supplier, March31.AddDays(1)));

        var ids = await ReadAsync(documents => documents.GetUnprocessedOrderIdsWithoutInvoiceAsync(_march, Token));

        ids.Should().BeEquivalentTo([never.Id, byAnotherSupplier.Id, onlySimilar.Id]);
    }

    [Fact]
    public async Task Run_for_one_supplier_sees_only_the_documents_of_that_supplier()
    {
        var invoice = Invoice("INV-1", _supplier, March1);
        var order = Order("PO-1", _supplier, March1);
        await App.SaveAsync(
            _supplier, _other, invoice, order, Invoice("INV-1", _other, March1), Order("PO-2", _other, March1));
        var run = Run(_supplier.Id);

        (await ReadAsync(d => d.GetUnprocessedInvoiceIdsAsync(run, Token))).Should().Equal(invoice.Id);
        (await ReadAsync(d => d.GetUnprocessedOrderIdsWithoutInvoiceAsync(run, Token))).Should().Equal(order.Id);
        (await ReadAsync(d => d.GetPossibleDuplicatesAsync(run, Token))).Should().ContainSingle().Which.Id.Should().Be(invoice.Id);
    }

    [Fact]
    public async Task Documents_with_a_result_in_this_run_are_not_processed_again()
    {
        var (done, open) = (Invoice("INV-1", _supplier, March1), Invoice("INV-2", _supplier, March1));
        var (doneOrder, openOrder) = (Order("PO-1", _supplier, March1), Order("PO-2", _supplier, March1));
        var earlierRun = Run();
        await App.SaveAsync(_supplier, done, open, doneOrder, openOrder, _march, earlierRun);
        await App.SaveAsync(
            Result(_march, done),
            ReconciliationResult.ForOrderWithoutInvoice(_march.Id, doneOrder, new MatchOutcome(ResultStatus.MissingInvoice, null, "test")),
            Result(earlierRun, open));

        (await ReadAsync(d => d.GetUnprocessedInvoiceIdsAsync(_march, Token))).Should().Equal(open.Id);
        (await ReadAsync(d => d.GetUnprocessedOrderIdsWithoutInvoiceAsync(_march, Token))).Should().Equal(openOrder.Id);
    }

    [Fact]
    public async Task Duplicate_is_found_even_if_its_original_is_years_old()
    {
        var copy = Invoice("inv-1", _supplier, March1);
        var similar = Invoice("STRASSE", _supplier, March1);
        await App.SaveAsync(
            _supplier,
            _other,
            Invoice("INV-1", _supplier, new DateOnly(2019, 1, 1)),
            copy,
            Invoice("STRAßE", _supplier, new DateOnly(2019, 1, 1)), // the same for SQL Server, not for us
            similar,
            Invoice("INV-2", _supplier, March1),
            Invoice("INV-2", _other, new DateOnly(2019, 1, 1)),
            Invoice("OLD-1", _supplier, new DateOnly(2019, 1, 1)));

        var headers = await ReadAsync(documents => documents.GetPossibleDuplicatesAsync(_march, Token));

        headers.Select(h => h.Number).Should().NotContain("OLD-1", "loading every old invoice would not end well");
        DuplicateInvoiceDetector.FindDuplicateIds(headers).Should().Equal(copy.Id);
    }

    [Fact]
    public async Task Thousands_of_documents_fit_in_one_batch()
    {
        const int count = 2_500; // SQL Server allows 2,100 parameters
        var orders = Enumerable.Range(0, count).Select(i => Order($"PO-{i}", _supplier, March1)).ToList();
        var invoices = orders.Select((order, i) => Invoice($"INV-{i}", _supplier, March1, order.Number)).ToList();
        await App.SaveAsync([_supplier, .. orders, .. invoices]);

        (await ReadAsync(d => d.GetInvoicesAsync([.. invoices.Select(i => i.Id)], Token))).Should().HaveCount(count);
        (await ReadAsync(d => d.GetOrdersAsync([.. orders.Select(o => o.Id)], Token))).Should().HaveCount(count);
        (await ReadAsync(d => d.GetOrdersByNumberAsync([.. orders.Select(o => o.Number)], Token))).Should().HaveCount(count);
    }

    /// <summary>
    /// Both cases mean the same: the run belongs to somebody else now. But SQL Server reports them with different errors,
    /// a changed row version or a duplicate key, depending on how far the other worker is.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_that_lost_its_run_cannot_save_and_learns_why(bool otherWorkerSavedTheSameResults)
    {
        var invoice = Invoice("INV-1", _supplier, March1);
        await App.SaveAsync(_supplier, invoice, _march);
        await using var services = Services();
        await using var lateScope = services.CreateAsyncScope();
        await using var fastScope = services.CreateAsyncScope();
        var late = lateScope.ServiceProvider.GetRequiredService<IReconciliationRunRepository>();
        var fast = fastScope.ServiceProvider.GetRequiredService<IReconciliationRunRepository>();
        var now = DateTimeOffset.UtcNow;

        var lateRun = (await late.FindAsync(_march.Id, Token))!;
        lateRun.Start(Guid.NewGuid(), now.AddHours(-1), TimeSpan.FromMinutes(1));
        await late.SaveChangesAsync(Token);
        var fastRun = (await fast.FindAsync(_march.Id, Token))!;
        fastRun.Start(Guid.NewGuid(), now, TimeSpan.FromMinutes(1));
        if (otherWorkerSavedTheSameResults)
        {
            fast.AddResults([Result(_march, invoice)]);
            fastRun.RecordResults([ResultStatus.MissingOrder]);
        }

        await fast.SaveChangesAsync(Token);

        late.AddResults([Result(_march, invoice)]);
        lateRun.RecordResults([ResultStatus.MissingOrder]);
        await FluentActions.Awaiting(() => late.SaveChangesAsync(Token)).Should().ThrowAsync<ConcurrencyException>();

        var expected = otherWorkerSavedTheSameResults ? 1 : 0;
        (await App.GetResultsAsync(_march.Id)).Results.TotalCount.Should().Be(expected);
        (await App.GetRunAsync(_march.Id)).Counts.MissingOrder.Should().Be(expected);
    }

    private static ReconciliationRun Run(Guid? supplierId = null) =>
        ReconciliationRun.Create(March1, March31, supplierId, DateTimeOffset.UtcNow);

    private static ReconciliationResult Result(ReconciliationRun run, Domain.Invoices.Invoice invoice) =>
        ReconciliationResult.ForInvoice(run.Id, invoice, order: null, new MatchOutcome(ResultStatus.MissingOrder, null, "test"));

    private async Task<IReadOnlyList<T>> ReadAsync<T>(Func<IDocumentReader, Task<IReadOnlyList<T>>> read)
    {
        await using var services = Services();
        await using var scope = services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<IDocumentReader>());
    }

    private ServiceProvider Services()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(TestWorker.Settings(App)).Build();
        return new ServiceCollection().AddLogging().AddApplication().AddInfrastructure(configuration).BuildServiceProvider();
    }
}
