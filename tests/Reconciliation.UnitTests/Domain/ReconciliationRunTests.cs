using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Domain;

public sealed class ReconciliationRunTests
{
    private static readonly DateTimeOffset _now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _later = _now.AddMinutes(1);
    private static readonly TimeSpan _leaseDuration = TimeSpan.FromMinutes(1);
    private static readonly Guid _lease = Guid.NewGuid();

    [Fact]
    public void New_run_is_pending()
    {
        var run = NewRun();

        run.Status.Should().Be(RunStatus.Pending);
        run.Progress.Should().Be(0);
    }

    [Fact]
    public void Period_must_not_end_before_it_starts()
    {
        var act = () => ReconciliationRun.Create(new DateOnly(2026, 3, 31), new DateOnly(2026, 3, 1), null, _now);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Empty_supplier_id_is_rejected()
    {
        var act = () => ReconciliationRun.Create(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), Guid.Empty, _now);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Run_that_processed_everything_completes()
    {
        var run = RunningRun();
        run.ReportProgress(processed: 10, total: 10);

        run.Complete(_later);

        run.Status.Should().Be(RunStatus.Completed);
        run.Progress.Should().Be(100);
        run.StartedAt.Should().Be(_now);
        run.FinishedAt.Should().Be(_later);
    }

    [Theory]
    [InlineData(3, 10)]
    [InlineData(999, 1000)] // 99.9% must not be rounded up to done
    public void Run_with_unprocessed_documents_cannot_complete(int processed, int total)
    {
        var run = RunningRun();
        run.ReportProgress(processed, total);

        var act = () => run.Complete(_later);

        act.Should().Throw<DomainException>();
        run.Status.Should().Be(RunStatus.Running);
    }

    [Fact]
    public void Run_that_never_reported_progress_cannot_complete()
    {
        var act = () => RunningRun().Complete(_later);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Run_for_an_empty_period_completes_once_it_reports_that()
    {
        var run = RunningRun();
        run.ReportProgress(processed: 0, total: 0);

        run.Complete(_later);

        run.Status.Should().Be(RunStatus.Completed);
        run.TotalResults.Should().Be(0);
    }

    [Fact]
    public void Every_result_status_has_its_own_counter()
    {
        var run = RunningRun();

        // A different count for each status, so mixed-up counters cannot cancel out.
        run.RecordResults(
        [
            .. Enumerable.Repeat(ResultStatus.Matched, 1),
            .. Enumerable.Repeat(ResultStatus.AmountMismatch, 2),
            .. Enumerable.Repeat(ResultStatus.MissingOrder, 3),
            .. Enumerable.Repeat(ResultStatus.MissingInvoice, 4),
            .. Enumerable.Repeat(ResultStatus.Duplicate, 5),
            .. Enumerable.Repeat(ResultStatus.CurrencyMismatch, 6),
        ]);

        run.MatchedCount.Should().Be(1);
        run.AmountMismatchCount.Should().Be(2);
        run.MissingOrderCount.Should().Be(3);
        run.MissingInvoiceCount.Should().Be(4);
        run.DuplicateCount.Should().Be(5);
        run.CurrencyMismatchCount.Should().Be(6);
        run.TotalResults.Should().Be(21);
    }

    [Fact]
    public void Results_can_be_recorded_only_while_running()
    {
        var act = () => NewRun().RecordResults([ResultStatus.Matched]);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Progress_never_goes_down()
    {
        var run = RunningRun();

        run.ReportProgress(processed: 5, total: 10);
        run.ReportProgress(processed: 2, total: 10);

        run.Progress.Should().Be(50);
    }

    [Theory]
    [InlineData(11, 10)]
    [InlineData(-1, 10)]
    public void Impossible_progress_is_rejected(int processed, int total)
    {
        var act = () => RunningRun().ReportProgress(processed, total);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Completed_run_cannot_be_started_again()
    {
        var act = () => CompletedRun().Start(Guid.NewGuid(), _later, _leaseDuration);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Pending_run_cannot_complete_without_running()
    {
        var act = () => NewRun().Complete(_now);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Failed_run_keeps_its_reason()
    {
        var run = RunningRun();

        run.Fail("Database timeout", _later);

        run.Status.Should().Be(RunStatus.Failed);
        run.FailureReason.Should().Be("Database timeout");
        run.FinishedAt.Should().Be(_later);
    }

    [Fact]
    public void Pending_run_can_fail()
    {
        var run = NewRun();

        run.Fail("Message broker unavailable", _later);

        run.Status.Should().Be(RunStatus.Failed);
    }

    [Fact]
    public void Completed_run_cannot_fail()
    {
        var act = () => CompletedRun().Fail("too late", _later);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Failed_run_cannot_fail_again_and_keeps_the_first_reason()
    {
        var run = RunningRun();
        run.Fail("first", _later);

        var act = () => run.Fail("second", _later);

        act.Should().Throw<DomainException>();
        run.FailureReason.Should().Be("first");
    }

    [Fact]
    public void Run_cannot_fail_without_a_reason()
    {
        var act = () => NewRun().Fail(" ", _now);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Run_held_by_a_worker_cannot_be_started_by_another_one()
    {
        var run = RunningRun();

        var act = () => run.Start(Guid.NewGuid(), _now.AddSeconds(59), _leaseDuration);

        act.Should().Throw<DomainException>();
        run.LeaseId.Should().Be(_lease);
    }

    [Fact]
    public void Run_of_a_crashed_worker_continues_where_it_stopped()
    {
        var run = RunningRun();
        run.RecordResults([ResultStatus.Matched]);
        run.ReportProgress(processed: 1, total: 2);
        var nextLease = Guid.NewGuid();

        run.Start(nextLease, _later, _leaseDuration);

        run.LeaseId.Should().Be(nextLease);
        run.LeaseExpiresAt.Should().Be(_later + _leaseDuration);
        run.FailedAttempts.Should().Be(1, "a lease that ran out means a crash");
        run.StartedAt.Should().Be(_now);
        run.Progress.Should().Be(50);
        run.MatchedCount.Should().Be(1);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)] // the worker was only shut down
    public void Released_run_can_be_started_at_once(bool attemptFailed, int failedAttempts)
    {
        var run = RunningRun();

        run.Release(attemptFailed);
        run.Start(Guid.NewGuid(), _now, _leaseDuration);

        run.Status.Should().Be(RunStatus.Running);
        run.FailedAttempts.Should().Be(failedAttempts, "the same failure must not be counted twice");
    }

    [Fact]
    public void Renewed_lease_keeps_other_workers_away_for_longer()
    {
        var run = RunningRun();

        run.RenewLease(_later, _leaseDuration);

        run.IsLeased(_later.AddSeconds(59)).Should().BeTrue();
        run.IsLeased(_later.AddSeconds(60)).Should().BeFalse();
    }

    [Fact]
    public void Lease_of_a_run_that_nobody_works_on_cannot_be_renewed_or_released()
    {
        foreach (var run in new[] { NewRun(), CompletedRun() })
        {
            var renew = () => run.RenewLease(_later, _leaseDuration);
            var release = () => run.Release(attemptFailed: true);

            renew.Should().Throw<DomainException>();
            release.Should().Throw<DomainException>();
            run.FailedAttempts.Should().Be(0);
        }
    }

    [Fact]
    public void Finished_run_is_held_by_nobody()
    {
        var failed = RunningRun();
        failed.Fail("why", _later);

        CompletedRun().LeaseId.Should().BeNull();
        failed.LeaseId.Should().BeNull();
        failed.IsFinished.Should().BeTrue();
    }

    [Fact]
    public void Batch_with_an_unknown_status_is_not_counted_at_all()
    {
        var run = RunningRun();

        var act = () => run.RecordResults([ResultStatus.Matched, (ResultStatus)99]);

        act.Should().Throw<DomainException>();
        run.TotalResults.Should().Be(0);
    }

    private static ReconciliationRun NewRun() =>
        ReconciliationRun.Create(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), supplierId: null, _now);

    private static ReconciliationRun RunningRun()
    {
        var run = NewRun();
        run.Start(_lease, _now, _leaseDuration);
        return run;
    }

    private static ReconciliationRun CompletedRun()
    {
        var run = RunningRun();
        run.ReportProgress(processed: 1, total: 1);
        run.Complete(_later);
        return run;
    }
}
