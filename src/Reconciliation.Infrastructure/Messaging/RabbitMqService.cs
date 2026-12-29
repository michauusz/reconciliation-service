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
    private volatile bool _blocked;

    /// <summary>For the health check: connected, all queues are declared, and RabbitMQ takes messages.</summary>
    public bool IsReady => _channel is { IsOpen: true } && !_blocked;

    protected virtual TimeSpan ConfirmTimeout => TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await connectionFactory.CreateConnectionAsync(stoppingToken);
                WatchForBlocking(connection);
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
                _blocked = false;
            }

            await Task.Delay(_reconnectDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Works until something goes wrong, which is reported with an exception. Never returns normally.</summary>
    protected abstract Task WorkAsync(IChannel channel, CancellationToken stoppingToken);

    /// <summary>Returns when RabbitMQ has confirmed the message.</summary>
    /// <exception cref="TimeoutException">No answer. RabbitMQ may still have the message, so it can arrive twice.</exception>
    protected async Task PublishAsync(
        IChannel channel, string exchange, string routingKey, BasicProperties properties, byte[] body, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConfirmTimeout);
        try
        {
            // mandatory: a message that no queue takes is an error, not a message that quietly disappears.
            await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties, body, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"RabbitMQ has not confirmed a message within {ConfirmTimeout}.");
        }
    }

    protected Task DeclareQueuesAsync(IChannel channel, CancellationToken cancellationToken) =>
        Topology.DeclareAsync(channel, options.Value.RetryDelays, cancellationToken);

    // When RabbitMQ runs out of memory or disk space, it keeps the connection but stops reading from it.
    private void WatchForBlocking(IConnection connection)
    {
        connection.ConnectionBlockedAsync += (_, blocked) =>
        {
            _blocked = true;
            logger.LogError("RabbitMQ takes no messages from {Service}: {Reason}.", GetType().Name, blocked.Reason);
            return Task.CompletedTask;
        };
        connection.ConnectionUnblockedAsync += (_, _) =>
        {
            _blocked = false;
            logger.LogInformation("RabbitMQ takes messages from {Service} again.", GetType().Name);
            return Task.CompletedTask;
        };
    }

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
