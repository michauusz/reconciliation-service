using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.Domain.Runs;

/// <summary>The outcome for one invoice, or for one order that has no invoice.</summary>
public sealed class ReconciliationResult
{
    // Takes plain values only, so a persistence layer can rebuild a result.
    private ReconciliationResult(
        Guid id, Guid runId, Guid? invoiceId, Guid? purchaseOrderId, ResultStatus status, decimal? difference, string reason)
    {
        Id = id;
        RunId = runId;
        InvoiceId = invoiceId;
        PurchaseOrderId = purchaseOrderId;
        Status = status;
        Difference = difference;
        Reason = reason;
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
        Create(runId, invoice.Id, order?.SupplierId == invoice.SupplierId ? order.Id : null, outcome);

    public static ReconciliationResult ForOrderWithoutInvoice(Guid runId, PurchaseOrder order, MatchOutcome outcome) =>
        Create(runId, invoiceId: null, order.Id, outcome);

    private static ReconciliationResult Create(Guid runId, Guid? invoiceId, Guid? purchaseOrderId, MatchOutcome outcome) =>
        new(Guid.CreateVersion7(), runId, invoiceId, purchaseOrderId, outcome.Status, outcome.Difference, outcome.Reason);
}
