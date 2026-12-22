using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>The invoice has no order number, the order does not exist, or it belongs to another supplier.</summary>
public sealed class MissingOrderRule : IInvoiceRule
{
    public MatchOutcome? Evaluate(InvoiceMatchContext context)
    {
        var invoice = context.Invoice;

        if (invoice.PurchaseOrderNumber is null)
        {
            return Missing("Invoice does not reference a purchase order.");
        }

        if (context.Order is null)
        {
            return Missing($"Purchase order {invoice.PurchaseOrderNumber} was not found.");
        }

        if (context.Order.SupplierId != invoice.SupplierId)
        {
            return Missing($"Purchase order {invoice.PurchaseOrderNumber} belongs to a different supplier.");
        }

        return null;
    }

    private static MatchOutcome Missing(string reason) => new(ResultStatus.MissingOrder, null, reason);
}
