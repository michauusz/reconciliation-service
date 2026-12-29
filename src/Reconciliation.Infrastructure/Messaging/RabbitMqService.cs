using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Reconciliation.Application.Runs;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// Keeps a background service connected. Whatever goes wrong (RabbitMQ not started yet, a lost connection, a closed
/// channel, a cancelled consumer, no database), the answer is the same: drop the connection, wait, start again. RabbitMQ then delivers
/// every message that was not acknowledged once more. The automatic recovery of the client is turned off,
/// because it does not bring back a closed channel and would hide what happens.
/// </summary>
internal abstract class RabbitMqService(
    IConnectionFactory connectionFactory, IOptions<ReconciliationOptions> options, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan _reconnectDelay = TimeSpan.FromSeconds(5);

    // Publishing waits for the confirmation of RabbitMQ and throws if the message was refused.
    private static readonly CreateChannelOptions _confirmed = new(
        publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);

    private volatile IChannel? _channel;

    /// <summary>For the health check: connected, and all queues are declared.</summary>
    public bool IsConnected => _channel is { IsOpen: true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await connectionFactory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(_confirmed, stoppingToken);
                await DeclareQueuesAsync(channel, stoppingToken);

                _channel = channel;
                logger.LogInformation("{Service} is connected to RabbitMQ.", GetType().Name);
                await WorkAsync(channel, stoppingToken);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return; // normal shutdown
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "{Service} stopped working. Trying again in {Delay}.", GetType().Name, _reconnectDelay);
            }
            finally
            {
                _channel = null;
            }

            await Task.Delay(_reconnectDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Works until something goes wrong, which is reported with an exception. Never returns normally.</summary>
    protected abstract Task WorkAsync(IChannel channel, CancellationToken stoppingToken);

    protected Task DeclareQueuesAsync(IChannel channel, CancellationToken cancellationToken) =>
        Topology.DeclareAsync(channel, options.Value.RetryDelays, cancellationToken);

    /// <summary>Every message carries the current trace, also the copy of a message that is tried again.</summary>
    protected static BasicProperties PersistentJson(string messageId, string type) => new()
    {
        Persistent = true, // survives a restart of RabbitMQ
        ContentType = "application/json",
        MessageId = messageId,
        Type = type,
        Headers = new Dictionary<string, object?> { [TraceContext.Header] = TraceContext.Current },
    };
}
