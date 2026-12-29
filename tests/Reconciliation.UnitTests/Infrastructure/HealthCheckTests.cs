using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RabbitMQ.Client;
using Reconciliation.Application.Runs;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.UnitTests.Infrastructure;

public sealed class HealthCheckTests
{
    [Fact]
    public async Task Database_that_does_not_answer_is_reported_before_the_caller_gives_up()
    {
        using var silent = new TcpListener(IPAddress.Loopback, port: 0); // takes connections and never says a word
        silent.Start();
        var check = new SqlServerHealthCheck($"Server=127.0.0.1,{((IPEndPoint)silent.LocalEndpoint).Port};User Id=sa;Password=unused");
        var watch = Stopwatch.StartNew();

        var result = await CheckAsync(check);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "docker compose does not wait longer");
    }

    [Theory]
    [InlineData(true, true, HealthStatus.Healthy)]
    [InlineData(false, true, HealthStatus.Unhealthy)]
    [InlineData(true, false, HealthStatus.Unhealthy)]
    public async Task Every_service_has_to_be_connected_to_RabbitMQ(bool firstIsConnected, bool secondIsConnected, HealthStatus expected)
    {
        using var first = new Service(firstIsConnected);
        using var second = new Service(secondIsConnected);
        await first.StartAsync(TestContext.Current.CancellationToken);
        await second.StartAsync(TestContext.Current.CancellationToken);
        await first.Working.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await second.Working.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var result = await CheckAsync(new RabbitMqHealthCheck(new IHostedService[] { first, second }));

        result.Status.Should().Be(expected);
        await first.StopAsync(CancellationToken.None);
        await second.StopAsync(CancellationToken.None);
    }

    private static Task<HealthCheckResult> CheckAsync(IHealthCheck check) => check.CheckHealthAsync(
        new HealthCheckContext { Registration = new HealthCheckRegistration("test", check, HealthStatus.Unhealthy, tags: null) },
        TestContext.Current.CancellationToken);

    private static IConnectionFactory RabbitMq(bool answers)
    {
        var factory = Substitute.For<IConnectionFactory>();
        if (!answers)
        {
            factory.CreateConnectionAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("no RabbitMQ"));
            return factory;
        }

        var channel = Substitute.For<IChannel>();
        channel.IsOpen.Returns(true);
        var connection = Substitute.For<IConnection>();
        connection.CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>()).Returns(channel);
        factory.CreateConnectionAsync(Arg.Any<CancellationToken>()).Returns(connection);
        return factory;
    }

    private sealed class Service(bool connects) : RabbitMqService(
        RabbitMq(connects), Options.Create(new ReconciliationOptions()), NullLogger.Instance)
    {
        private readonly TaskCompletionSource _working = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completed when the service works. One that cannot connect has nothing to wait for.</summary>
        public Task Working => connects ? _working.Task : Task.CompletedTask;

        protected override Task WorkAsync(IChannel channel, CancellationToken stoppingToken)
        {
            _working.SetResult();
            return Task.Delay(Timeout.Infinite, stoppingToken);
        }
    }
}
