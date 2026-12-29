using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.ProcessRun;
using Reconciliation.Application.Runs.ReleaseRun;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Application;

public sealed class ProcessRunTests
{
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryStore _store;
    private readonly IOptions<ReconciliationOptions> _options = Options.Create(new ReconciliationOptions
    {
        BatchSize = 2,
        LeaseDuration = TimeSpan.FromMinutes(1),
        RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], // so the third failed attempt is the last one
    });

    public ProcessRunTests()
    {
        _store = new InMemoryStore(ReconciliationRun.Create(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), supplierId: null, _time.Now));
    }

    [Fact]
    public async Task Every_document_gets_one_result_and_the_run_completes()
    {
        AddDocuments();

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.Completed);

        ShouldBeCompleteAndCorrect();
    }

    [Fact]
    public async Task Original_from_an_earlier_period_makes_the_invoice_a_duplicate()
    {
        _store.Orders.Add(TestData.Order());
        _store.Invoices.Add(TestData.Invoice(issueDate: new DateOnly(2026, 2, 10)));
        _store.Invoices.Add(TestData.Invoice(issueDate: new DateOnly(2026, 3, 10)));

        await ProcessAsync();

        _store.Results.Should().ContainSingle().Which.Status.Should().Be(ResultStatus.Duplicate);
    }

    [Fact]
    public async Task Invoice_that_arrives_while_the_documents_are_listed_is_not_passed_over()
    {
        _store.Orders.Add(TestData.Order());
        _store.BetweenLists = () => _store.Invoices.Add(TestData.Invoice());

        await ProcessAsync();

        _store.Results.Should().Contain(r => r.InvoiceId != null && r.Status == ResultStatus.Matched);
    }

    [Fact]
    public async Task Period_without_documents_completes()
    {
        (await ProcessAsync()).Should().Be(ProcessRunOutcome.Completed);

        Run.Status.Should().Be(RunStatus.Completed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Next_attempt_continues_after_a_failure_at_any_save(int failingSave)
    {
        AddDocuments();
        _store.BeforeSave = save =>
        {
            if (save == failingSave)
            {
                throw new TimeoutException();
            }
        };

        await FluentActions.Awaiting(ProcessAsync).Should().ThrowAsync<TimeoutException>();
        Run.TotalResults.Should().Be(_store.Results.Count, "counters are saved together with the results they count");
        var savedBefore = _store.Results.ToList();

        _store.BeforeSave = _ => { };
        _time.Now += TimeSpan.FromMinutes(1); // nobody gave the run back, so its lease has to run out
        (await ProcessAsync()).Should().Be(ProcessRunOutcome.Completed);

        ShouldBeCompleteAndCorrect();
        savedBefore.Should().BeSubsetOf(_store.Results, "finished work is not done again");
    }

    [Fact]
    public async Task Every_batch_reports_the_progress()
    {
        AddDocuments();
        var progress = new List<int>();
        _store.BeforeSave = _ => progress.Add(Run.Progress); // what a caller of the API sees until this save

        await ProcessAsync();

        progress.Should().Equal(0, 0, 40, 80, 100);
    }

    [Fact]
    public async Task Every_batch_renews_the_lease()
    {
        AddDocuments();
        var expiry = new List<DateTimeOffset?>();
        _store.BeforeSave = _ =>
        {
            expiry.Add(Run.LeaseExpiresAt);
            _time.Now += TimeSpan.FromSeconds(40); // two saves take longer than one lease
        };

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.Completed);

        expiry.OfType<DateTimeOffset>().Should().HaveCountGreaterThan(2).And.OnlyHaveUniqueItems().And.BeInAscendingOrder();
    }

    [Fact]
    public async Task Repeated_message_about_a_finished_run_changes_nothing()
    {
        AddDocuments();
        await ProcessAsync();
        var saves = _store.Saves;

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.AlreadyFinished);

        _store.Saves.Should().Be(saves);
    }

    [Fact]
    public async Task Run_held_by_another_worker_is_left_alone()
    {
        Run.Start(Guid.NewGuid(), _time.Now, TimeSpan.FromMinutes(1));

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.HeldByAnotherWorker);

        _store.Saves.Should().Be(0);
    }

    [Theory]
    [InlineData(1)] // both workers start the run at the same moment
    [InlineData(2)] // the other worker took over a run that was too slow
    public async Task Worker_that_lost_the_run_stops_and_does_not_fail_it(int conflictingSave)
    {
        AddDocuments();
        _store.BeforeSave = save =>
        {
            if (save == conflictingSave)
            {
                throw InMemoryStore.Conflict();
            }
        };

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.HeldByAnotherWorker);

        _store.Saves.Should().Be(conflictingSave);
    }

    [Fact]
    public async Task Run_that_crashed_every_worker_fails_in_the_end()
    {
        AddDocuments();

        for (var crash = 1; crash <= 3; crash++)
        {
            Run.Start(Guid.NewGuid(), _time.Now, TimeSpan.FromMinutes(1));
            _time.Now += TimeSpan.FromMinutes(1);
        }

        (await ProcessAsync()).Should().Be(ProcessRunOutcome.GaveUp);

        Run.Status.Should().Be(RunStatus.Failed);
        Run.FailureReason.Should().Contain("tried 3 times");
        _store.Results.Should().BeEmpty();
    }

    [Fact]
    public async Task Document_that_disappears_during_the_run_does_not_become_a_success()
    {
        AddDocuments();
        _store.BeforeSave = save =>
        {
            if (save == 2)
            {
                _store.Invoices.RemoveAt(_store.Invoices.Count - 1);
            }
        };

        await FluentActions.Awaiting(ProcessAsync).Should().ThrowAsync<InvalidOperationException>();

        Run.Status.Should().Be(RunStatus.Running);
    }

    [Fact]
    public async Task Document_that_disappears_after_an_attempt_reached_100_percent_does_not_become_a_success()
    {
        AddDocuments();
        _store.BeforeSave = save =>
        {
            if (save == 5)
            {
                throw new TimeoutException(); // everything is saved except the status Completed
            }
        };
        await FluentActions.Awaiting(ProcessAsync).Should().ThrowAsync<TimeoutException>();
        Run.Progress.Should().Be(100);

        _time.Now += TimeSpan.FromMinutes(1);
        _store.Invoices.AddRange([TestData.Invoice("INV-5"), TestData.Invoice("INV-6"), TestData.Invoice("INV-7")]);
        _store.BeforeSave = save =>
        {
            if (save == 7) // after the documents were listed, before the batch with the last one
            {
                _store.Invoices.RemoveAt(_store.Invoices.Count - 1);
            }
        };

        await FluentActions.Awaiting(ProcessAsync).Should().ThrowAsync<InvalidOperationException>();

        Run.Status.Should().Be(RunStatus.Running);
    }

    [Fact]
    public async Task Unknown_run_is_reported()
    {
        var command = new ProcessRunCommand(Guid.NewGuid(), Guid.NewGuid());

        (await Handler().Handle(command, TestContext.Current.CancellationToken)).Should().Be(ProcessRunOutcome.RunNotFound);
    }

    [Fact]
    public async Task Failed_attempts_are_counted_until_the_run_fails()
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var lease = Guid.NewGuid();
            Run.Start(lease, _time.Now, TimeSpan.FromMinutes(1));

            (await ReleaseAsync(lease, attemptFailed: true)).Should().Be(new ReleasedRun(attempt, GaveUp: attempt == 3));
        }

        Run.Status.Should().Be(RunStatus.Failed);
        Run.FailureReason.Should().Contain("tried 3 times");
    }

    [Fact]
    public async Task Shutdown_gives_the_run_back_without_counting_a_failure()
    {
        var lease = Guid.NewGuid();
        Run.Start(lease, _time.Now, TimeSpan.FromMinutes(1));

        (await ReleaseAsync(lease, attemptFailed: false)).Should().Be(new ReleasedRun(0, GaveUp: false));

        Run.IsLeased(_time.Now).Should().BeFalse();
        _store.Saves.Should().Be(1);
    }

    [Fact]
    public async Task Late_worker_cannot_release_a_run_that_another_one_holds()
    {
        var current = Guid.NewGuid();
        Run.Start(current, _time.Now, TimeSpan.FromMinutes(1));

        await ReleaseAsync(Guid.NewGuid(), attemptFailed: true);

        Run.LeaseId.Should().Be(current);
        Run.FailedAttempts.Should().Be(0);
        _store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task Release_that_loses_the_race_does_not_claim_that_the_run_failed()
    {
        var lease = Guid.NewGuid();
        Run.Start(lease, _time.Now, TimeSpan.FromMinutes(1));
        Run.Release(attemptFailed: true);
        Run.Start(lease, _time.Now, TimeSpan.FromMinutes(1));
        Run.Release(attemptFailed: true);
        Run.Start(lease, _time.Now, TimeSpan.FromMinutes(1));
        _store.BeforeSave = _ => throw InMemoryStore.Conflict();

        (await ReleaseAsync(lease, attemptFailed: true)).GaveUp.Should().BeFalse();
    }

    // Four invoices and one order without invoice: three batches of at most two.
    private void AddDocuments()
    {
        _store.Orders.AddRange(
        [
            TestData.Order("PO-1"), TestData.Order("PO-2"), TestData.Order("PO-3", currency: "PLN"), TestData.Order("PO-4"),
        ]);
        _store.Invoices.AddRange(
        [
            TestData.Invoice("INV-1", orderNumber: "PO-1"),
            TestData.Invoice("INV-2", orderNumber: "PO-2", net: 150m),
            TestData.Invoice("INV-3", orderNumber: "PO-3"),
            TestData.Invoice("INV-4", orderNumber: "PO-404"),
        ]);
    }

    private void ShouldBeCompleteAndCorrect()
    {
        _store.Results.Select(r => r.Status).Should().BeEquivalentTo(
        [
            ResultStatus.Matched, ResultStatus.AmountMismatch, ResultStatus.CurrencyMismatch,
            ResultStatus.MissingOrder, ResultStatus.MissingInvoice,
        ]);
        Run.Status.Should().Be(RunStatus.Completed);
        Run.Progress.Should().Be(100);
        Run.TotalResults.Should().Be(5);
    }

    private ReconciliationRun Run => _store.Run;

    private Task<ProcessRunOutcome> ProcessAsync() =>
        Handler().Handle(new ProcessRunCommand(Run.Id, Guid.NewGuid()), TestContext.Current.CancellationToken);

    private ProcessRunHandler Handler() =>
        new(_store, _store, InvoiceMatcher.CreateDefault(AmountTolerance.Exact), _options, _time);

    private Task<ReleasedRun> ReleaseAsync(Guid leaseId, bool attemptFailed) =>
        new ReleaseRunHandler(_store, _options, _time)
            .Handle(new ReleaseRunCommand(Run.Id, leaseId, attemptFailed), TestContext.Current.CancellationToken);
}
