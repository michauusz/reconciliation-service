using System.Globalization;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>Invoice net amount differs from the order total by more than the tolerance.</summary>
public sealed class AmountMismatchRule(AmountTolerance tolerance) : IInvoiceRule
{
    public MatchOutcome? Evaluate(InvoiceMatchContext context)
    {
        if (context.Order is not { } order || order.Currency != context.Invoice.Currency)
        {
            return null;
        }

        var expected = order.TotalAmount.Amount;
        var actual = context.Invoice.NetAmount.Amount;

        if (tolerance.IsWithin(expected, actual))
        {
            return null;
        }

        var difference = actual - expected;

        return new MatchOutcome(
            ResultStatus.AmountMismatch,
            difference,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Invoice net {actual:0.00} differs from order total {expected:0.00} by {difference:0.00} {order.Currency}."));
    }
}
