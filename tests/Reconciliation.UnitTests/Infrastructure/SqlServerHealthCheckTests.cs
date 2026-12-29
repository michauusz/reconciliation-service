using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.UnitTests.Infrastructure;

public sealed class SqlServerHealthCheckTests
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

    private static Task<HealthCheckResult> CheckAsync(IHealthCheck check) => check.CheckHealthAsync(
        new HealthCheckContext { Registration = new HealthCheckRegistration("test", check, HealthStatus.Unhealthy, tags: null) },
        TestContext.Current.CancellationToken);
}
