using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>
/// An order from the reconciled period has no invoice at all. Which orders these are is a question
/// for the database; this rule only says how such an order is reported.
/// </summary>
public sealed class MissingInvoiceRule
{
    public MatchOutcome Evaluate(PurchaseOrder orderWithoutInvoice) =>
        new(ResultStatus.MissingInvoice, null, $"No invoice references purchase order {orderWithoutInvoice.Number}.");
}
