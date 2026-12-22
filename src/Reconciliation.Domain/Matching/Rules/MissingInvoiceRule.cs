using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>An order from the reconciled period has no invoice at all.</summary>
public sealed class MissingInvoiceRule
{
    public MatchOutcome? Evaluate(PurchaseOrder order, bool hasInvoice) =>
        hasInvoice
            ? null
            : new MatchOutcome(ResultStatus.MissingInvoice, null, $"No invoice references purchase order {order.Number}.");
}
