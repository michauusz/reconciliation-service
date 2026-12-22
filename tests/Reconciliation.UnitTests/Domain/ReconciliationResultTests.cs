using AwesomeAssertions;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Domain;

public sealed class ReconciliationResultTests
{
    private static readonly Guid _runId = new("0193f0a0-0000-7000-8000-000000000001");

    [Fact]
    public void Invoice_result_links_the_run_the_invoice_and_the_order()
    {
        var invoice = TestData.Invoice();
        var order = TestData.Order();

        var result = ReconciliationResult.ForInvoice(
            _runId, invoice, order, new MatchOutcome(ResultStatus.AmountMismatch, 5m, "why"));

        result.RunId.Should().Be(_runId);
        result.InvoiceId.Should().Be(invoice.Id);
        result.PurchaseOrderId.Should().Be(order.Id);
        result.Status.Should().Be(ResultStatus.AmountMismatch);
        result.Difference.Should().Be(5m);
        result.Reason.Should().Be("why");
    }

    [Fact]
    public void Invoice_result_does_not_link_an_order_of_another_supplier()
    {
        var invoice = TestData.Invoice(supplierId: TestData.SupplierA);
        var order = TestData.Order(supplierId: TestData.SupplierB);

        var result = ReconciliationResult.ForInvoice(
            _runId, invoice, order, new MatchOutcome(ResultStatus.MissingOrder, null, "why"));

        result.PurchaseOrderId.Should().BeNull();
    }

    [Fact]
    public void Order_without_invoice_links_only_the_order()
    {
        var order = TestData.Order();

        var result = ReconciliationResult.ForOrderWithoutInvoice(
            _runId, order, new MatchOutcome(ResultStatus.MissingInvoice, null, "why"));

        result.InvoiceId.Should().BeNull();
        result.PurchaseOrderId.Should().Be(order.Id);
    }

    [Fact]
    public void Status_that_was_never_set_is_not_a_valid_status()
    {
        Enum.IsDefined(default(ResultStatus)).Should().BeFalse("an unset status must not read as Matched");
    }
}
