using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>Invoice and order use different currencies, so their amounts cannot be compared.</summary>
public sealed class CurrencyMismatchRule : IInvoiceRule
{
    public MatchOutcome? Evaluate(InvoiceMatchContext context)
    {
        if (context.Order is not { } order || order.Currency == context.Invoice.Currency)
        {
            return null;
        }

        return new MatchOutcome(
            ResultStatus.CurrencyMismatch,
            null,
            $"Invoice is in {context.Invoice.Currency}, purchase order {order.Number} is in {order.Currency}.");
    }
}
