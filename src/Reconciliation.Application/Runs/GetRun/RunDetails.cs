using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.GetRun;

/// <param name="Progress">0 to 100.</param>
/// <param name="FailureReason">Why the run failed, in words meant for the caller. Set only when the status is Failed.</param>
/// <param name="Counts">Number of results found so far, by status.</param>
public sealed record RunDetails(
    Guid Id,
    RunStatus Status,
    int Progress,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    Guid? SupplierId,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? FailureReason,
    RunCounts Counts);

public sealed record RunCounts(
    int Matched, int AmountMismatch, int MissingOrder, int MissingInvoice, int Duplicate, int CurrencyMismatch);
