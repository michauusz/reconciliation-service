using Reconciliation.Domain.Common;

namespace Reconciliation.Domain.Runs;

/// <summary>
/// One reconciliation request and its progress. Status changes only through the methods below,
/// so a run can never go back from Completed or Failed, and a failed run always has a reason.
/// </summary>
public sealed class ReconciliationRun
{
    private ReconciliationRun(Guid id, DateTimeOffset requestedAt, DateOnly periodFrom, DateOnly periodTo, Guid? supplierId)
    {
        Id = id;
        RequestedAt = requestedAt;
        PeriodFrom = periodFrom;
        PeriodTo = periodTo;
        SupplierId = supplierId;
        Status = RunStatus.Pending;
    }

    public Guid Id { get; }

    public DateTimeOffset RequestedAt { get; }

    public DateOnly PeriodFrom { get; }

    public DateOnly PeriodTo { get; }

    /// <summary>Limits the run to one supplier; null means all suppliers.</summary>
    public Guid? SupplierId { get; }

    public RunStatus Status { get; private set; }

    /// <summary>0 to 100, rounded down, so 100 means everything was processed. Never goes down.</summary>
    public int Progress { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public string? FailureReason { get; private set; }

    public int MatchedCount { get; private set; }

    public int AmountMismatchCount { get; private set; }

    public int MissingOrderCount { get; private set; }

    public int MissingInvoiceCount { get; private set; }

    public int DuplicateCount { get; private set; }

    public int CurrencyMismatchCount { get; private set; }

    public int TotalResults =>
        MatchedCount + AmountMismatchCount + MissingOrderCount + MissingInvoiceCount + DuplicateCount + CurrencyMismatchCount;

    public static ReconciliationRun Create(DateOnly periodFrom, DateOnly periodTo, Guid? supplierId, DateTimeOffset requestedAt)
    {
        if (periodFrom > periodTo)
        {
            throw new DomainException($"Period start {periodFrom:yyyy-MM-dd} is after period end {periodTo:yyyy-MM-dd}.");
        }

        if (supplierId == Guid.Empty)
        {
            throw new DomainException("Supplier id cannot be empty. Use null for all suppliers.");
        }

        return new ReconciliationRun(Guid.CreateVersion7(), requestedAt, periodFrom, periodTo, supplierId);
    }

    public void Start(DateTimeOffset now)
    {
        EnsureStatus(RunStatus.Pending, "start");
        Status = RunStatus.Running;
        StartedAt = now;
    }

    public void RecordResults(IEnumerable<ResultStatus> statuses)
    {
        EnsureStatus(RunStatus.Running, "record results for");

        foreach (var status in statuses)
        {
            switch (status)
            {
                case ResultStatus.Matched: MatchedCount++; break;
                case ResultStatus.AmountMismatch: AmountMismatchCount++; break;
                case ResultStatus.MissingOrder: MissingOrderCount++; break;
                case ResultStatus.MissingInvoice: MissingInvoiceCount++; break;
                case ResultStatus.Duplicate: DuplicateCount++; break;
                case ResultStatus.CurrencyMismatch: CurrencyMismatchCount++; break;
                default: throw new DomainException($"Unknown result status {status}.");
            }
        }
    }

    public void ReportProgress(int processed, int total)
    {
        EnsureStatus(RunStatus.Running, "report progress for");

        if (processed < 0 || total < 0 || processed > total)
        {
            throw new DomainException($"Invalid progress {processed} of {total}.");
        }

        var percent = total == 0 ? 100 : (int)(processed * 100L / total);
        Progress = Math.Max(Progress, percent);
    }

    /// <summary>
    /// Only a run that processed everything can complete. An empty period must be reported too,
    /// with ReportProgress(0, 0), so "nothing to do" is never confused with "nothing was done".
    /// </summary>
    public void Complete(DateTimeOffset now)
    {
        EnsureStatus(RunStatus.Running, "complete");

        if (Progress < 100)
        {
            throw new DomainException($"Cannot complete run {Id} at {Progress}% progress.");
        }

        Status = RunStatus.Completed;
        FinishedAt = now;
    }

    /// <summary>A pending run can fail too, for example when it cannot be handed over to the worker.</summary>
    public void Fail(string reason, DateTimeOffset now)
    {
        if (Status is not (RunStatus.Pending or RunStatus.Running))
        {
            throw new DomainException($"Cannot fail run {Id} in status {Status}.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("A failed run needs a reason.");
        }

        Status = RunStatus.Failed;
        FailureReason = reason;
        FinishedAt = now;
    }

    private void EnsureStatus(RunStatus expected, string action)
    {
        if (Status != expected)
        {
            throw new DomainException($"Cannot {action} run {Id} in status {Status}.");
        }
    }
}
