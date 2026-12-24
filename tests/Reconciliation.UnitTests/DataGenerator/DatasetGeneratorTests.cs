using AwesomeAssertions;
using Reconciliation.DataGenerator;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Matching.Rules;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.DataGenerator;

public sealed class DatasetGeneratorTests
{
    private static readonly Dataset _dataset = DatasetGenerator.Generate(supplierCount: 10, orderCount: 1_000, seed: 1);

    [Fact]
    public void Reconciling_the_generated_documents_gives_the_announced_results()
    {
        var matcher = InvoiceMatcher.CreateDefault(new AmountTolerance(absolute: 0.01m, percent: 0.5m));
        var ordersByNumber = _dataset.Orders.ToDictionary(o => o.Number);
        var duplicates = DuplicateInvoiceDetector.FindDuplicateIds(_dataset.Invoices.Select(i => i.ToHeader()));
        var invoiced = _dataset.Invoices.Select(i => (i.SupplierId, i.PurchaseOrderNumber)).ToHashSet();

        var invoiceResults = _dataset.Invoices.Select(i => matcher.Match(new InvoiceMatchContext(
            i, i.PurchaseOrderNumber is { } n ? ordersByNumber.GetValueOrDefault(n) : null, duplicates.Contains(i.Id))));
        var orderResults = _dataset.Orders
            .Where(o => !invoiced.Contains((o.SupplierId, o.Number)))
            .Select(o => new MissingInvoiceRule().Evaluate(o));

        invoiceResults.Concat(orderResults).CountBy(r => r.Status).ToDictionary()
            .Should().BeEquivalentTo(_dataset.ExpectedResults);
    }

    [Fact]
    public void Every_result_status_occurs()
    {
        _dataset.ExpectedResults.Keys.Should().BeEquivalentTo(Enum.GetValues<ResultStatus>());
        _dataset.ExpectedResults.Values.Should().AllSatisfy(count => count.Should().BePositive());
    }

    [Fact]
    public void Same_seed_gives_the_same_documents()
    {
        var again = DatasetGenerator.Generate(supplierCount: 10, orderCount: 1_000, seed: 1);

        again.Orders.Select(o => (o.Number, o.OrderDate, o.TotalAmount))
            .Should().Equal(_dataset.Orders.Select(o => (o.Number, o.OrderDate, o.TotalAmount)));
        again.Invoices.Select(i => (i.Number, i.IssueDate, i.GrossAmount))
            .Should().Equal(_dataset.Invoices.Select(i => (i.Number, i.IssueDate, i.GrossAmount)));
    }

    [Fact]
    public void All_documents_fall_in_the_announced_period()
    {
        _dataset.Orders.Select(o => o.OrderDate).Concat(_dataset.Invoices.Select(i => i.IssueDate))
            .Should().AllSatisfy(d => d.Should().BeOnOrAfter(DatasetGenerator.PeriodFrom).And.BeOnOrBefore(DatasetGenerator.PeriodTo));
    }
}
