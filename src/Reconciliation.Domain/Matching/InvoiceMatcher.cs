using Reconciliation.Domain.Common;
using Reconciliation.Domain.Matching.Rules;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching;

/// <summary>
/// Runs the rules in order; the first rule that returns an outcome wins.
/// If no rule objects, the invoice is matched. To add a rule, write a class
/// that implements <see cref="IInvoiceRule"/> and put it in the list at the right place.
/// </summary>
/// <remarks>
/// Known limitation: one invoice per order. Each invoice is compared with the whole order total,
/// so partial invoices are reported as mismatches, and a second full invoice with a different
/// number is reported as matched.
/// </remarks>
public sealed class InvoiceMatcher(IReadOnlyList<IInvoiceRule> rules)
{
    /// <summary>
    /// The order matters: a duplicate is reported as a duplicate even if its order is missing,
    /// and amounts are compared only after the currencies are known to be the same.
    /// </summary>
    public static InvoiceMatcher CreateDefault(AmountTolerance tolerance) =>
        new(
        [
            new DuplicateInvoiceRule(),
            new MissingOrderRule(),
            new CurrencyMismatchRule(),
            new AmountMismatchRule(tolerance),
        ]);

    public MatchOutcome Match(InvoiceMatchContext context)
    {
        foreach (var rule in rules)
        {
            if (rule.Evaluate(context) is { } outcome)
            {
                return outcome;
            }
        }

        // The rules decide what is wrong. If a list of rules forgets to check for a missing order,
        // that must be an error here and not a silent match. Subtract also rejects mixed currencies.
        if (context.Order is not { } order)
        {
            throw new DomainException($"No rule handled invoice {context.Invoice.Number}, which has no order.");
        }

        var difference = context.Invoice.NetAmount.Subtract(order.TotalAmount).Amount;

        return new MatchOutcome(ResultStatus.Matched, difference, "Invoice matches the purchase order.");
    }
}
