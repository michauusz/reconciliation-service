using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// Looks at the connections that do the work instead of opening one more: RabbitMQ can be up while the consumer is not connected.
/// A RabbitMQ that hangs without closing the connections is noticed after about half a minute, see the heartbeat in AddMessaging.
/// </summary>
internal sealed class RabbitMqHealthCheck(IEnumerable<IHostedService> services) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var notReady = services.OfType<RabbitMqService>().Where(s => !s.IsReady).Select(s => s.GetType().Name).ToList();

        return Task.FromResult(notReady.Count == 0
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not connected, or RabbitMQ takes no messages: {string.Join(", ", notReady)}."));
    }
}
