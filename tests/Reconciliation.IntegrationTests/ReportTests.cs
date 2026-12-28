using AwesomeAssertions;
using Reconciliation.Application.Reports;
using Reconciliation.DataGenerator;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;
using Reconciliation.IntegrationTests.Setup;
using static Reconciliation.IntegrationTests.Setup.Documents;

namespace Reconciliation.IntegrationTests;

public sealed class ReportTests(Containers containers) : IntegrationTest(containers)
{
    private static readonly DateTimeOffset _now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly Supplier _supplier = Supplier("Paper & Co");

    [Fact]
    public async Task Report_agrees_with_the_results_of_the_newest_run()
    {
        var dataset = DatasetGenerator.Generate(supplierCount: 5, orderCount: 300, seed: 1);
        await App.SaveAsync(dataset);
        await App.StartWorkerAsync();
        await App.WaitForEndAsync(await App.RequestRunAsync());
        var newest = await App.RequestRunAsync();
        await App.WaitForEndAsync(newest);
        var expected = (await App.GetAllResultsAsync(newest)).GroupBy(r => r.SupplierName).ToDictionary(
            g => g.Key, g => (Documents: g.Count(), Discrepancies: g.Count(r => r.Status != ResultStatus.Matched)));

        var suppliers = await GetReportAsync(DatasetGenerator.PeriodFrom, DatasetGenerator.PeriodTo);

        suppliers.ToDictionary(s => s.SupplierName, s => (s.Documents, s.Discrepancies)).Should().BeEquivalentTo(expected);
        suppliers.Should().BeInDescendingOrder(s => s.Discrepancies);
        suppliers.Sum(s => s.ShareOfAllPercent).Should().BeApproximately(100m, 0.05m);
    }

    [Fact]
    public async Task Suppliers_are_ranked_and_compared()
    {
        var (second, third, mostlyFine, fine) = (Supplier("B"), Supplier("C"), Supplier("D"), Supplier("E"));
        await App.SaveAsync(_supplier, second, third, mostlyFine, fine);
        await SaveRunAsync(
            Results(_supplier, ResultStatus.Matched, ResultStatus.Duplicate, ResultStatus.AmountMismatch, ResultStatus.AmountMismatch),
            Results(second, ResultStatus.MissingOrder, ResultStatus.Duplicate, ResultStatus.Matched),
            Results(third, ResultStatus.CurrencyMismatch, ResultStatus.CurrencyMismatch),
            Results(mostlyFine, ResultStatus.Matched, ResultStatus.Matched, ResultStatus.Matched, ResultStatus.MissingOrder),
            Results(fine, ResultStatus.Matched));

        (await GetReportAsync()).Should().BeEquivalentTo(
        [
            new SupplierDiscrepancies(1, _supplier.Id, "Paper & Co", 4, 3, 75.00m, 37.50m, ResultStatus.AmountMismatch, 2),
            new SupplierDiscrepancies(2, second.Id, "B", 3, 2, 66.67m, 25.00m, ResultStatus.Duplicate, 1), // a tie: first by name
            new SupplierDiscrepancies(2, third.Id, "C", 2, 2, 100.00m, 25.00m, ResultStatus.CurrencyMismatch, 2),
            new SupplierDiscrepancies(4, mostlyFine.Id, "D", 4, 1, 25.00m, 12.50m, ResultStatus.MissingOrder, 1), // not "Matched"
            new SupplierDiscrepancies(5, fine.Id, "E", 1, 0, 0m, 0m, null, 0),
        ], options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task Only_the_newest_completed_run_counts_for_a_document()
    {
        var corrected = Invoice("INV-1", _supplier, March1);
        var onlyInOlderRun = Invoice("INV-2", _supplier, March1);
        await App.SaveAsync(_supplier, corrected, onlyInOlderRun);
        await SaveRunAsync(_now, run => run.Complete(_now), [(corrected, ResultStatus.AmountMismatch), (onlyInOlderRun, ResultStatus.Duplicate)]);
        await SaveRunAsync(_now.AddDays(1), run => run.Complete(_now.AddDays(1)), [(corrected, ResultStatus.Matched)]);
        await SaveRunAsync(_now.AddDays(2), run => run.Fail("test", _now.AddDays(2)), [(corrected, ResultStatus.MissingOrder)]);
        await SaveRunAsync(_now.AddDays(3), _ => { }, [(corrected, ResultStatus.MissingOrder)]); // still running

        var supplier = (await GetReportAsync()).Should().ContainSingle().Subject;

        (supplier.Documents, supplier.Discrepancies, supplier.MostCommonProblem).Should().Be((2, 1, ResultStatus.Duplicate));
    }

    [Fact]
    public async Task Interrupted_run_that_ends_late_does_not_replace_the_results_of_a_newer_one()
    {
        var corrected = Invoice("INV-1", _supplier, March1);
        await App.SaveAsync(_supplier, corrected);
        await SaveRunAsync(_now, run => run.Complete(_now.AddDays(2)), [(corrected, ResultStatus.AmountMismatch)]);
        await SaveRunAsync(_now.AddDays(1), run => run.Complete(_now.AddDays(1)), [(corrected, ResultStatus.Matched)]);

        (await GetReportAsync()).Should().ContainSingle().Which.Discrepancies.Should().Be(0);
    }

    [Fact]
    public async Task Report_can_cover_several_shorter_runs()
    {
        var (february, march) = (Invoice("INV-1", _supplier, March1.AddDays(-1)), Invoice("INV-2", _supplier, March1));
        await App.SaveAsync(_supplier, february, march);
        await SaveRunAsync(_now, run => run.Complete(_now), [(february, ResultStatus.Duplicate)], March1.AddMonths(-1), March1.AddDays(-1));
        await SaveRunAsync(_now, run => run.Complete(_now), [(march, ResultStatus.Matched)]);

        var supplier = (await GetReportAsync(from: March1.AddMonths(-1))).Should().ContainSingle().Subject;

        (supplier.Documents, supplier.Discrepancies).Should().Be((2, 1));
    }

    [Fact]
    public async Task Order_stops_being_a_discrepancy_when_its_invoice_arrives()
    {
        var (first, waiting, invoicedLater) = (Order("PO-0", _supplier, March1), Order("PO-1", _supplier, March31), Order("PO-2", _supplier, March31));
        var other = Supplier("Other supplier");
        var run = CompletedRun();
        await App.SaveAsync(
            _supplier, other, first, waiting, invoicedLater, run,
            Invoice("INV-1", _supplier, March31.AddDays(2), order: "PO-2"),
            Invoice("INV-2", other, March31.AddDays(2), order: "PO-1")); // not from the supplier of the order
        var missing = new MatchOutcome(ResultStatus.MissingInvoice, null, "test");
        await App.SaveAsync(
            ReconciliationResult.ForOrderWithoutInvoice(run.Id, first, missing),
            ReconciliationResult.ForOrderWithoutInvoice(run.Id, waiting, missing),
            ReconciliationResult.ForOrderWithoutInvoice(run.Id, invoicedLater, missing));

        var supplier = (await GetReportAsync()).Should().ContainSingle().Subject;

        (supplier.Documents, supplier.Discrepancies).Should().Be((2, 2));
    }

    [Fact]
    public async Task Period_is_about_the_dates_of_the_documents_and_includes_both_ends()
    {
        var invoices = new[] { March1.AddDays(-1), March1, March31, March31.AddDays(1) }
            .Select((date, i) => Invoice($"INV-{i}", _supplier, date)).ToList();
        await App.SaveAsync([_supplier, .. invoices]);
        await SaveRunAsync(_now, run => run.Complete(_now), invoices.Select(i => (i, ResultStatus.Matched)), March1.AddMonths(-1), March31.AddMonths(1));

        (await GetReportAsync()).Should().ContainSingle().Which.Documents.Should().Be(2);
        (await GetReportAsync(March31.AddYears(1), March31.AddYears(1))).Should().BeEmpty();
    }

    [Fact]
    public async Task Run_counts_even_if_it_shares_only_one_day_with_the_report()
    {
        var (first, last) = (Invoice("INV-1", _supplier, March1), Invoice("INV-2", _supplier, March31));
        await App.SaveAsync(_supplier, first, last);
        await SaveRunAsync(_now, run => run.Complete(_now), [(first, ResultStatus.Matched), (last, ResultStatus.Matched)]);

        (await GetReportAsync(from: March1.AddMonths(-1), to: March1)).Should().ContainSingle().Which.Documents.Should().Be(1);
        (await GetReportAsync(from: March31, to: March31.AddMonths(1))).Should().ContainSingle().Which.Documents.Should().Be(1);
    }

    private async Task<IReadOnlyList<SupplierDiscrepancies>> GetReportAsync(DateOnly? from = null, DateOnly? to = null) =>
        (await App.GetAsync<DiscrepancyReport>(
            $"/api/reports/discrepancies-by-supplier?from={from ?? March1:yyyy-MM-dd}&to={to ?? March31:yyyy-MM-dd}")).Suppliers;

    private static ReconciliationRun CompletedRun()
    {
        var run = StartedRun(_now, March1, March31);
        run.Complete(_now);
        return run;
    }

    private static ReconciliationRun StartedRun(DateTimeOffset at, DateOnly from, DateOnly to)
    {
        var run = ReconciliationRun.Create(from, to, supplierId: null, at);
        run.Start(Guid.NewGuid(), at, TimeSpan.FromMinutes(1));
        run.ReportProgress(0, 0);
        return run;
    }

    private static List<(Invoice Invoice, ResultStatus Status)> Results(Supplier supplier, params ResultStatus[] statuses) =>
        statuses.Select((status, i) => (Invoice($"INV-{i}", supplier, March1), status)).ToList();

    private async Task SaveRunAsync(params List<(Invoice Invoice, ResultStatus Status)>[] results)
    {
        var all = results.SelectMany(r => r).ToList();
        await App.SaveAsync(all.Select(r => r.Invoice));
        await SaveRunAsync(_now, run => run.Complete(_now), all);
    }

    private async Task SaveRunAsync(
        DateTimeOffset at, Action<ReconciliationRun> end, IEnumerable<(Invoice Invoice, ResultStatus Status)> results, DateOnly? from = null, DateOnly? to = null)
    {
        var run = StartedRun(at, from ?? March1, to ?? March31);
        end(run);
        await App.SaveAsync(run);
        await App.SaveAsync(results.Select(r => ReconciliationResult.ForInvoice(run.Id, r.Invoice, order: null, new MatchOutcome(r.Status, null, "test"))));
    }
}
