using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.Domain.Runs;

/// <summary>The outcome for one invoice, or for one order that has no invoice.</summary>
public sealed class ReconciliationResult
{
    private ReconciliationResult(Guid runId, Guid? invoiceId, Guid? purchaseOrderId, MatchOutcome outcome)
    {
        Id = Guid.CreateVersion7();
        RunId = runId;
        InvoiceId = invoiceId;
        PurchaseOrderId = purchaseOrderId;
        Status = outcome.Status;
        Difference = outcome.Difference;
        Reason = outcome.Reason;
    }

    public Guid Id { get; }

    public Guid RunId { get; }

    public Guid? InvoiceId { get; }

    public Guid? PurchaseOrderId { get; }

    public ResultStatus Status { get; }

    /// <summary>Invoice net minus order total, in the shared currency. Null when it cannot be computed.</summary>
    public decimal? Difference { get; }

    public string Reason { get; }

    /// <summary>Links the order only if it belongs to the invoice's supplier; otherwise the reason explains it.</summary>
    public static ReconciliationResult ForInvoice(Guid runId, Invoice invoice, PurchaseOrder? order, MatchOutcome outcome) =>
        new(runId, invoice.Id, order?.SupplierId == invoice.SupplierId ? order.Id : null, outcome);

    public static ReconciliationResult ForOrderWithoutInvoice(Guid runId, PurchaseOrder order, MatchOutcome outcome) =>
        new(runId, invoiceId: null, order.Id, outcome);
}
