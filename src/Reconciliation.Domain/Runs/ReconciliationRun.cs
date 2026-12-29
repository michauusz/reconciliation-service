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

    /// <summary>
    /// The worker that holds the run now. A worker renews its lease with every batch. If it crashes,
    /// the lease runs out and another worker can continue. Every worker uses its own clock. If the clocks differ, a lease can end
    /// too early, which is counted as a crash, or too late, so that the run of a crashed worker waits longer. Neither damages
    /// data: a worker that has lost the run cannot save.
    /// </summary>
    public Guid? LeaseId { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    /// <summary>Attempts that ended with an error or a crash. A normal shutdown of the worker does not count.</summary>
    public int FailedAttempts { get; private set; }

    public int MatchedCount { get; private set; }

    public int AmountMismatchCount { get; private set; }

    public int MissingOrderCount { get; private set; }

    public int MissingInvoiceCount { get; private set; }

    public int DuplicateCount { get; private set; }

    public int CurrencyMismatchCount { get; private set; }

    public bool IsFinished => Status is RunStatus.Completed or RunStatus.Failed;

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

    public bool IsLeased(DateTimeOffset now) => LeaseExpiresAt > now;

    /// <summary>
    /// Gives the run to one worker: a new run, or one that an earlier attempt left unfinished.
    /// Results and progress of earlier attempts stay, so the work continues where it stopped.
    /// </summary>
    public void Start(Guid leaseId, DateTimeOffset now, TimeSpan leaseDuration)
    {
        if (IsFinished || IsLeased(now))
        {
            throw new DomainException($"Cannot start run {Id} in status {Status}, leased until {LeaseExpiresAt:O}.");
        }

        if (LeaseId is not null)
        {
            FailedAttempts++; // the last worker neither finished nor gave the run back, so it crashed
        }

        Status = RunStatus.Running;
        StartedAt ??= now;
        LeaseId = leaseId;
        LeaseExpiresAt = now + leaseDuration;
    }

    public void RenewLease(DateTimeOffset now, TimeSpan leaseDuration)
    {
        EnsureStatus(RunStatus.Running, "renew the lease of");
        LeaseExpiresAt = now + leaseDuration;
    }

    /// <summary>Gives the run back unfinished, so that the next attempt does not have to wait for the lease to run out.</summary>
    public void Release(bool attemptFailed)
    {
        EnsureStatus(RunStatus.Running, "release");

        if (attemptFailed)
        {
            FailedAttempts++;
        }

        ClearLease();
    }

    public void RecordResults(IReadOnlyCollection<ResultStatus> statuses)
    {
        EnsureStatus(RunStatus.Running, "record results for");

        // Checked before counting, so a refused batch leaves no half-counted numbers behind.
        if (statuses.Any(status => !Enum.IsDefined(status)))
        {
            throw new DomainException($"Unknown result status in a batch of run {Id}.");
        }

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
        ClearLease();
    }

    /// <summary>The reason is shown to the caller of the API, so it must not contain exception details. Those belong in the log.</summary>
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
        ClearLease();
    }

    private void ClearLease()
    {
        LeaseId = null;
        LeaseExpiresAt = null;
    }

    private void EnsureStatus(RunStatus expected, string action)
    {
        if (Status != expected)
        {
            throw new DomainException($"Cannot {action} run {Id} in status {Status}.");
        }
    }
}
