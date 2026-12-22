using Reconciliation.Domain.Common;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.Domain.Matching;

/// <summary>
/// Everything the rules need about one invoice: the order found by its order number (if any)
/// and whether it repeats an earlier invoice. Finding these is the caller's job, so the rules stay pure.
/// </summary>
public sealed record InvoiceMatchContext
{
    public InvoiceMatchContext(Invoice invoice, PurchaseOrder? order, bool isDuplicate)
    {
        // Comparing an invoice with an order it does not mention could report a false match.
        if (order is not null && order.Number != invoice.PurchaseOrderNumber)
        {
            throw new DomainException(
                $"Invoice {invoice.Number} references order '{invoice.PurchaseOrderNumber}', not '{order.Number}'.");
        }

        Invoice = invoice;
        Order = order;
        IsDuplicate = isDuplicate;
    }

    public Invoice Invoice { get; }

    public PurchaseOrder? Order { get; }

    public bool IsDuplicate { get; }
}
