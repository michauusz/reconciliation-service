using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Reconciliation.Application.Runs;
using Reconciliation.Infrastructure.Messaging;

namespace Reconciliation.UnitTests.Messaging;

/// <summary>What a service of the worker does with its connection, and what the health check says about it.</summary>
public sealed class RabbitMqServiceTests
{
    [Theory]
    [InlineData(true, true, HealthStatus.Healthy)]
    [InlineData(false, true, HealthStatus.Unhealthy)]
    [InlineData(true, false, HealthStatus.Unhealthy)]
    public async Task Every_service_has_to_be_connected(bool firstIsConnected, bool secondIsConnected, HealthStatus expected)
    {
        using var first = await StartAsync(new RabbitMq(firstIsConnected));
        using var second = await StartAsync(new RabbitMq(secondIsConnected));

        (await HealthAsync(first, second)).Should().Be(expected);
    }

    [Fact]
    public async Task Worker_is_not_ready_while_RabbitMQ_takes_no_messages()
    {
        var rabbitMq = new RabbitMq(answers: true);
        using var service = await StartAsync(rabbitMq);

        rabbitMq.Connection.ConnectionBlockedAsync +=
            Raise.Event<AsyncEventHandler<ConnectionBlockedEventArgs>>(rabbitMq.Connection, new ConnectionBlockedEventArgs("low on memory"));
        (await HealthAsync(service)).Should().Be(HealthStatus.Unhealthy);

        rabbitMq.Connection.ConnectionUnblockedAsync += Raise.Event<AsyncEventHandler<AsyncEventArgs>>(rabbitMq.Connection, new AsyncEventArgs());
        (await HealthAsync(service)).Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Publishing_does_not_wait_for_ever_for_a_confirmation()
    {
        var rabbitMq = new RabbitMq(answers: true);
        using var service = await StartAsync(rabbitMq);
        rabbitMq.Channel.BasicPublishAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<BasicProperties>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask(Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>())));

        var publish = () => service.PublishAsync(rabbitMq.Channel).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await publish.Should().ThrowAsync<TimeoutException>().WithMessage("RabbitMQ has not confirmed*");
    }

    private static async Task<Service> StartAsync(RabbitMq rabbitMq)
    {
        var service = new Service(rabbitMq.Factory);
        await service.StartAsync(TestContext.Current.CancellationToken);
        if (rabbitMq.Answers)
        {
            await service.Working.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        return service;
    }

    private static async Task<HealthStatus> HealthAsync(params IHostedService[] services)
    {
        var check = new RabbitMqHealthCheck(services);
        var context = new HealthCheckContext { Registration = new HealthCheckRegistration("test", check, HealthStatus.Unhealthy, tags: null) };
        return (await check.CheckHealthAsync(context, TestContext.Current.CancellationToken)).Status;
    }

    private sealed class RabbitMq
    {
        public RabbitMq(bool answers)
        {
            Answers = answers;
            Channel.IsOpen.Returns(true);
            Connection.CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>()).Returns(Channel);
            var connect = Factory.CreateConnectionAsync(Arg.Any<CancellationToken>());
            _ = answers ? connect.Returns(Connection) : connect.ThrowsAsync(new IOException("no RabbitMQ"));
        }

        public bool Answers { get; }

        public IConnectionFactory Factory { get; } = Substitute.For<IConnectionFactory>();

        public IConnection Connection { get; } = Substitute.For<IConnection>();

        public IChannel Channel { get; } = Substitute.For<IChannel>();
    }

    private sealed class Service(IConnectionFactory factory) : RabbitMqService(
        factory, Options.Create(new ReconciliationOptions()), NullLogger.Instance)
    {
        private readonly TaskCompletionSource _working = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Working => _working.Task;

        protected override TimeSpan ConfirmTimeout => TimeSpan.FromMilliseconds(50);

        public Task PublishAsync(IChannel channel) => PublishAsync(channel, "", "test", new BasicProperties(), [], CancellationToken.None);

        protected override Task WorkAsync(IChannel channel, CancellationToken stoppingToken)
        {
            _working.SetResult();
            return Task.Delay(Timeout.Infinite, stoppingToken);
        }
    }
}
