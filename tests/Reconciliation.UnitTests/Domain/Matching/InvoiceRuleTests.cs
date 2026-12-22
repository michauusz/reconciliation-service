using AwesomeAssertions;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Matching.Rules;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Domain.Matching;

public sealed class InvoiceRuleTests
{
    private static readonly AmountTolerance _tolerance = new(absolute: 0.01m, percent: 0m);

    [Fact]
    public void Duplicate_rule_flags_a_repeated_invoice()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(), TestData.Order(), isDuplicate: true);

        new DuplicateInvoiceRule().Evaluate(context)!.Status.Should().Be(ResultStatus.Duplicate);
    }

    [Fact]
    public void Duplicate_rule_ignores_an_original_invoice()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(), TestData.Order(), isDuplicate: false);

        new DuplicateInvoiceRule().Evaluate(context).Should().BeNull();
    }

    [Fact]
    public void Missing_order_rule_flags_an_invoice_without_order_number()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(orderNumber: null), order: null, isDuplicate: false);

        var outcome = new MissingOrderRule().Evaluate(context);

        outcome!.Status.Should().Be(ResultStatus.MissingOrder);
        outcome.Reason.Should().Contain("does not reference");
    }

    [Fact]
    public void Missing_order_rule_flags_an_unknown_order_number()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(orderNumber: "PO-404"), order: null, isDuplicate: false);

        var outcome = new MissingOrderRule().Evaluate(context);

        outcome!.Status.Should().Be(ResultStatus.MissingOrder);
        outcome.Reason.Should().Contain("PO-404 was not found");
    }

    [Fact]
    public void Missing_order_rule_flags_an_order_of_another_supplier()
    {
        var order = TestData.Order(supplierId: TestData.SupplierB);
        var context = new InvoiceMatchContext(TestData.Invoice(supplierId: TestData.SupplierA), order, isDuplicate: false);

        var outcome = new MissingOrderRule().Evaluate(context);

        outcome!.Status.Should().Be(ResultStatus.MissingOrder);
        outcome.Reason.Should().Contain("different supplier");
    }

    [Fact]
    public void Missing_order_rule_passes_when_the_order_matches_the_supplier()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(), TestData.Order(), isDuplicate: false);

        new MissingOrderRule().Evaluate(context).Should().BeNull();
    }

    [Fact]
    public void Currency_rule_flags_different_currencies()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(currency: "PLN"), TestData.Order(currency: "EUR"), isDuplicate: false);

        var outcome = new CurrencyMismatchRule().Evaluate(context);

        outcome!.Status.Should().Be(ResultStatus.CurrencyMismatch);
        outcome.Difference.Should().BeNull("amounts in different currencies cannot be compared");
    }

    [Fact]
    public void Amount_rule_flags_a_difference_outside_the_tolerance()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(net: 110m), TestData.Order(total: 100m), isDuplicate: false);

        var outcome = new AmountMismatchRule(_tolerance).Evaluate(context);

        outcome!.Status.Should().Be(ResultStatus.AmountMismatch);
        outcome.Difference.Should().Be(10m);
    }

    [Theory]
    [InlineData(100.01)]
    [InlineData(99.99)]
    public void Amount_rule_accepts_a_difference_within_the_tolerance(decimal invoiceNet)
    {
        var context = new InvoiceMatchContext(TestData.Invoice(net: invoiceNet), TestData.Order(total: 100m), isDuplicate: false);

        new AmountMismatchRule(_tolerance).Evaluate(context).Should().BeNull();
    }

    [Fact]
    public void Amount_rule_does_not_compare_amounts_in_different_currencies()
    {
        var context = new InvoiceMatchContext(
            TestData.Invoice(currency: "PLN", net: 500m), TestData.Order(currency: "EUR", total: 100m), isDuplicate: false);

        new AmountMismatchRule(_tolerance).Evaluate(context).Should().BeNull();
    }

    [Fact]
    public void Missing_invoice_rule_flags_an_order_without_invoice()
    {
        var outcome = new MissingInvoiceRule().Evaluate(TestData.Order(number: "PO-7"), hasInvoice: false);

        outcome!.Status.Should().Be(ResultStatus.MissingInvoice);
        outcome.Reason.Should().Contain("PO-7");
    }

    [Fact]
    public void Missing_invoice_rule_ignores_an_invoiced_order()
    {
        new MissingInvoiceRule().Evaluate(TestData.Order(), hasInvoice: true).Should().BeNull();
    }
}
