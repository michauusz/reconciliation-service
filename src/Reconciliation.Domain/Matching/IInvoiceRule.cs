namespace Reconciliation.Domain.Matching;

/// <summary>
/// One matching rule. Returns an outcome when the rule decides the result,
/// or null to let the next rule in the pipeline look at the invoice.
/// </summary>
public interface IInvoiceRule
{
    MatchOutcome? Evaluate(InvoiceMatchContext context);
}
