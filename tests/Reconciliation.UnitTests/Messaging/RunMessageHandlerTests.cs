using AwesomeAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.ProcessRun;
using Reconciliation.Application.Runs.ReleaseRun;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.UnitTests.Api;

namespace Reconciliation.UnitTests.Messaging;

public sealed class RunMessageHandlerTests : IDisposable
{
    private static readonly Guid _runId = Guid.NewGuid();
    private static readonly TimeSpan _first = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _second = TimeSpan.FromSeconds(30);

    private readonly List<ISender> _senders = []; // one per scope
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly LogCollector _logs = new();
    private readonly ServiceProvider _services;

    public RunMessageHandlerTests() => _services = new ServiceCollection()
        .AddLogging(logging => logging.AddProvider(_logs))
        .AddScoped(_ =>
        {
            _senders.Add(_sender);
            return _sender;
        })
        .Configure<ReconciliationOptions>(options => options.RetryDelays = [_first, _second])
        .AddSingleton<RunMessageHandler>()
        .BuildServiceProvider();

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData(ProcessRunOutcome.Completed)]
    [InlineData(ProcessRunOutcome.AlreadyFinished)]
    public async Task Finished_run_acknowledges_the_message(ProcessRunOutcome outcome)
    {
        ProcessingReturns(outcome);

        (await HandleAsync()).Should().Be(new MessageAction.Acknowledge());
    }

    [Theory]
    [InlineData(ProcessRunOutcome.GaveUp)]
    [InlineData(ProcessRunOutcome.RunNotFound)]
    public async Task Hopeless_message_is_put_aside_and_logged_as_an_error(ProcessRunOutcome outcome)
    {
        ProcessingReturns(outcome);

        (await HandleAsync()).Should().Be(new MessageAction.DeadLetter());

        _logs.HasError.Should().BeTrue();
    }

    [Fact]
    public async Task Run_held_by_another_worker_is_checked_again_because_that_worker_may_crash()
    {
        ProcessingReturns(ProcessRunOutcome.HeldByAnotherWorker);

        (await HandleAsync()).Should().Be(new MessageAction.Retry(_first));

        await _sender.DidNotReceiveWithAnyArgs().Send(default(ReleaseRunCommand)!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(0, 5)] // it broke before the run was even started
    [InlineData(1, 5)]
    [InlineData(2, 30)]
    [InlineData(3, 30)]
    public async Task Failed_attempt_is_logged_released_and_repeated_with_a_growing_delay(int failedAttempts, int delaySeconds)
    {
        var error = new InvalidOperationException("no database");
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
        ReleaseReturns(new ReleasedRun(failedAttempts, GaveUp: false));

        (await HandleAsync()).Should().Be(new MessageAction.Retry(TimeSpan.FromSeconds(delaySeconds)));

        (await _logs.FirstExceptionAsync(TestContext.Current.CancellationToken)).Should().Be((LogLevel.Error, error));
        var lease = Sent<ProcessRunCommand>().LeaseId;
        Sent<ReleaseRunCommand>().Should().Be(new ReleaseRunCommand(_runId, lease, AttemptFailed: true));
        _senders.Should().HaveCount(2, "the broken scope would try to save its broken changes again");
    }

    [Fact]
    public async Task Last_failed_attempt_puts_the_message_aside()
    {
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        ReleaseReturns(new ReleasedRun(3, GaveUp: true));

        (await HandleAsync()).Should().Be(new MessageAction.DeadLetter());

        _logs.Errors.Should().Contain(message => message.Contains("failed for good after 3 attempts"));
    }

    [Fact]
    public async Task Failure_that_cannot_be_recorded_keeps_the_message()
    {
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        _sender.Send(Arg.Any<ReleaseRunCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        (await HandleAsync()).Should().Be(new MessageAction.Retry(_second));

        _logs.Errors.Should().Contain(message => message.Contains("could not be released"));
    }

    [Fact]
    public async Task Shutdown_gives_the_run_back_and_leaves_the_message_in_the_queue()
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).Returns<ProcessRunOutcome>(_ =>
        {
            stopping.Cancel();
            throw new InvalidOperationException("Operation cancelled by user."); // what SqlClient does
        });
        ReleaseReturns(new ReleasedRun(0, GaveUp: false));

        await FluentActions.Awaiting(() => HandleAsync(stopping.Token)).Should().ThrowAsync<OperationCanceledException>();

        Sent<ReleaseRunCommand>().AttemptFailed.Should().BeFalse();
        await _sender.Received(1).Send(Arg.Any<ReleaseRunCommand>(), CancellationToken.None);
        _logs.HasError.Should().BeFalse();
    }

    private void ProcessingReturns(ProcessRunOutcome outcome) =>
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).Returns(outcome);

    private void ReleaseReturns(ReleasedRun released) =>
        _sender.Send(Arg.Any<ReleaseRunCommand>(), Arg.Any<CancellationToken>()).Returns(released);

    private T Sent<T>() => _sender.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<T>().Single();

    private Task<MessageAction> HandleAsync(CancellationToken? stoppingToken = null) =>
        _services.GetRequiredService<RunMessageHandler>().HandleAsync(_runId, stoppingToken ?? TestContext.Current.CancellationToken);
}
