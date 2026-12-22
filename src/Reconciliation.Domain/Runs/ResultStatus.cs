namespace Reconciliation.Domain.Runs;

/// <summary>Starts at 1 on purpose: a status nobody set must not read as Matched.</summary>
public enum ResultStatus
{
    Matched = 1,
    AmountMismatch,
    MissingOrder,
    MissingInvoice,
    Duplicate,
    CurrencyMismatch,
}
