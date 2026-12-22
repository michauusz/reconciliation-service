using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Matching.Rules;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Domain.Matching;

public sealed class InvoiceMatcherTests
{
    private static readonly AmountTolerance _tolerance = new(absolute: 0.01m, percent: 0m);

    private readonly InvoiceMatcher _matcher = InvoiceMatcher.CreateDefault(_tolerance);

    [Fact]
    public void Invoice_that_passes_every_rule_is_matched_with_its_difference()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(net: 100.01m), TestData.Order(total: 100m), isDuplicate: false);

        var outcome = _matcher.Match(context);

        outcome.Status.Should().Be(ResultStatus.Matched);
        outcome.Difference.Should().Be(0.01m);
    }

    // The tests below go through the default pipeline on purpose: they fail if a rule is left out of it.
    [Theory]
    [InlineData(null)]
    [InlineData("PO-404")]
    public void Default_pipeline_reports_an_invoice_without_a_matching_order(string? orderNumber)
    {
        var context = new InvoiceMatchContext(TestData.Invoice(orderNumber: orderNumber), order: null, isDuplicate: false);

        _matcher.Match(context).Status.Should().Be(ResultStatus.MissingOrder);
    }

    [Fact]
    public void Default_pipeline_reports_an_order_of_another_supplier_as_missing()
    {
        var context = new InvoiceMatchContext(
            TestData.Invoice(supplierId: TestData.SupplierA), TestData.Order(supplierId: TestData.SupplierB), isDuplicate: false);

        _matcher.Match(context).Status.Should().Be(ResultStatus.MissingOrder);
    }

    [Fact]
    public void Default_pipeline_reports_an_amount_outside_the_tolerance()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(net: 90m), TestData.Order(total: 100m), isDuplicate: false);

        var outcome = _matcher.Match(context);

        outcome.Status.Should().Be(ResultStatus.AmountMismatch);
        outcome.Difference.Should().Be(-10m, "the supplier invoiced less than was ordered");
    }

    [Fact]
    public void Default_pipeline_reports_a_currency_mismatch_and_does_not_compare_amounts()
    {
        var context = new InvoiceMatchContext(
            TestData.Invoice(currency: "PLN", net: 430m), TestData.Order(currency: "EUR", total: 100m), isDuplicate: false);

        _matcher.Match(context).Status.Should().Be(ResultStatus.CurrencyMismatch);
    }

    [Fact]
    public void Duplicate_wins_over_a_missing_order()
    {
        var context = new InvoiceMatchContext(TestData.Invoice(orderNumber: null), order: null, isDuplicate: true);

        _matcher.Match(context).Status.Should().Be(ResultStatus.Duplicate);
    }

    [Fact]
    public void New_rules_can_be_added_without_changing_the_matcher()
    {
        var alwaysMismatch = new FixedRule(new MatchOutcome(ResultStatus.AmountMismatch, 1m, "test rule"));
        var matcher = new InvoiceMatcher([alwaysMismatch]);

        var outcome = matcher.Match(new InvoiceMatchContext(TestData.Invoice(), TestData.Order(), isDuplicate: false));

        outcome.Reason.Should().Be("test rule");
    }

    [Fact]
    public void Missing_order_that_no_rule_handles_is_an_error_not_a_match()
    {
        var matcher = new InvoiceMatcher([new AmountMismatchRule(_tolerance)]);

        var act = () => matcher.Match(new InvoiceMatchContext(TestData.Invoice(), order: null, isDuplicate: false));

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Mixed_currencies_that_no_rule_handles_are_an_error_not_a_match()
    {
        var matcher = new InvoiceMatcher([new AmountMismatchRule(_tolerance)]);

        var act = () => matcher.Match(new InvoiceMatchContext(
            TestData.Invoice(currency: "PLN"), TestData.Order(currency: "EUR"), isDuplicate: false));

        act.Should().Throw<DomainException>();
    }

    private sealed class FixedRule(MatchOutcome outcome) : IInvoiceRule
    {
        public MatchOutcome? Evaluate(InvoiceMatchContext context) => outcome;
    }
}
