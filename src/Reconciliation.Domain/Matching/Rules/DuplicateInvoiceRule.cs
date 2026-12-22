using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching.Rules;

/// <summary>The same supplier sent the same invoice number again.</summary>
public sealed class DuplicateInvoiceRule : IInvoiceRule
{
    public MatchOutcome? Evaluate(InvoiceMatchContext context) =>
        context.IsDuplicate
            ? new MatchOutcome(
                ResultStatus.Duplicate, null, $"Invoice {context.Invoice.Number} was already received from this supplier.")
            : null;
}
