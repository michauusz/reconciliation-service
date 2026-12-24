using System.Text;
using AwesomeAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.ProcessRun;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.UnitTests.Api;

namespace Reconciliation.UnitTests.Messaging;

/// <summary>The consumer with a fake channel: which answer RabbitMQ gets, and that the consumer never just stops.</summary>
public sealed class ReconciliationRequestedConsumerTests : IAsyncLifetime
{
    private const ulong Tag = 7;

    private readonly IChannel _channel = Substitute.For<IChannel>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly LogCollector _logs = new();
    private readonly TaskCompletionSource<IAsyncBasicConsumer> _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ServiceProvider _services;
    private readonly ReconciliationRequestedConsumer _service;

    public ReconciliationRequestedConsumerTests()
    {
        _channel.BasicConsumeAsync(default!, default, default!, default, default, default, default!, default)
            .ReturnsForAnyArgs(call =>
            {
                _registered.TrySetResult(call.Arg<IAsyncBasicConsumer>());
                return "consumer";
            });
        _channel.WhenForAnyArgs(c => c.BasicAckAsync(default, default, default)).Do(_ => _answered.TrySetResult());
        _channel.WhenForAnyArgs(c => c.BasicRejectAsync(default, default, default)).Do(_ => _answered.TrySetResult());

        var connection = Substitute.For<IConnection>();
        connection.CreateChannelAsync(default, default).ReturnsForAnyArgs(_channel);
        var factory = Substitute.For<IConnectionFactory>();
        factory.CreateConnectionAsync(default(CancellationToken)).ReturnsForAnyArgs(connection);

        _services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(_logs))
            .AddScoped(_ => _sender)
            .Configure<ReconciliationOptions>(options => options.RetryDelays = [TimeSpan.FromSeconds(1.5)])
            .AddSingleton(factory)
            .AddSingleton<RunMessageHandler>()
            .AddSingleton<ReconciliationRequestedConsumer>()
            .BuildServiceProvider();
        _service = _services.GetRequiredService<ReconciliationRequestedConsumer>();
    }

    public async ValueTask InitializeAsync() => await _service.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(CancellationToken.None);
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Cancelled_consumer_is_an_error_and_not_a_silent_end()
    {
        var consumer = await ConsumerAsync();

        await consumer.HandleBasicCancelAsync("consumer", TestContext.Current.CancellationToken);

        (await _logs.FirstExceptionAsync(TestContext.Current.CancellationToken)).Exception.Message.Should().Contain("cancelled the consumer");
    }

    [Fact]
    public async Task Closed_channel_is_an_error_and_not_a_silent_end()
    {
        await ConsumerAsync();

        _channel.ChannelShutdownAsync += Raise.Event<AsyncEventHandler<ShutdownEventArgs>>(
            _channel, new ShutdownEventArgs(ShutdownInitiator.Peer, 406, "PRECONDITION_FAILED"));

        (await _logs.FirstExceptionAsync(TestContext.Current.CancellationToken)).Exception.Message.Should().Contain("PRECONDITION_FAILED");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"runId":"00000000-0000-0000-0000-000000000000"}""")]
    public async Task Unreadable_message_goes_to_the_dead_letter_queue(string body)
    {
        await DeliverAsync(body);

        await _channel.Received(1).BasicRejectAsync(Tag, requeue: false, Arg.Any<CancellationToken>());
        _sender.ReceivedCalls().Should().BeEmpty();
        _logs.HasError.Should().BeTrue();
    }

    [Fact]
    public async Task Finished_run_is_acknowledged()
    {
        var runId = Guid.NewGuid();
        ProcessingReturns(ProcessRunOutcome.Completed);

        await DeliverAsync($$"""{"runId":"{{runId}}"}""");

        await _channel.Received(1).BasicAckAsync(Tag, multiple: false, Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(Arg.Is<ProcessRunCommand>(c => c.RunId == runId), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Message_to_repeat_is_copied_to_the_retry_queue_before_it_is_acknowledged()
    {
        ProcessingReturns(ProcessRunOutcome.HeldByAnotherWorker);

        await DeliverAsync($$"""{"runId":"{{Guid.NewGuid()}}"}""");

        Received.InOrder(() =>
        {
            _channel.BasicPublishAsync(
                "", "reconciliation-requested.retry-1.5s", true, Arg.Any<BasicProperties>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
            _channel.BasicAckAsync(Tag, false, Arg.Any<CancellationToken>());
        });
    }

    private void ProcessingReturns(ProcessRunOutcome outcome) =>
        _sender.Send(Arg.Any<ProcessRunCommand>(), Arg.Any<CancellationToken>()).Returns(outcome);

    private Task<IAsyncBasicConsumer> ConsumerAsync() =>
        _registered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private async Task DeliverAsync(string body)
    {
        var consumer = await ConsumerAsync();
        await consumer.HandleBasicDeliverAsync(
            "consumer", Tag, false, "", "", new BasicProperties(), Encoding.UTF8.GetBytes(body), TestContext.Current.CancellationToken);
        await _answered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
