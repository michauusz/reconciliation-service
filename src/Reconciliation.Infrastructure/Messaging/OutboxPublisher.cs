using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Runs;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// Moves messages from the outbox table to RabbitMQ. A message is deleted only after RabbitMQ has confirmed it.
/// A crash between the two sends it again, so consumers must expect every message more than once.
/// </summary>
internal sealed class OutboxPublisher(
    IConnectionFactory connectionFactory,
    IServiceScopeFactory scopes,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxPublisher> logger) : RabbitMqService(connectionFactory, options, logger)
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _pauseAfterRefusal = TimeSpan.FromMinutes(1);

    protected override async Task WorkAsync(IChannel channel, CancellationToken stoppingToken)
    {
        // Without the check, a publisher with nothing to publish would not notice that it has lost its connection.
        while (channel.IsOpen)
        {
            if (!await PublishNextAsync(channel, stoppingToken))
            {
                await Task.Delay(_pollInterval, stoppingToken);
            }
        }

        throw new InvalidOperationException($"The channel was closed: {channel.CloseReason?.ReplyText}");
    }

    // One message per transaction, so a problem with one message never sends the others again.
    private async Task<bool> PublishNextAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReconciliationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Locks the row until the commit. READPAST lets a second worker skip it and take the next one.
        var now = timeProvider.GetUtcNow();
        var messages = await db.OutboxMessages
            .FromSql($"SELECT TOP (1) * FROM OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK) WHERE PublishAfter <= {now} ORDER BY Id")
            .ToListAsync(cancellationToken);

        if (messages is not [var message])
        {
            return false;
        }

        using var step = TraceContext.Continue("Publish message", message.TraceParent);
        using var runScope = RunIdOf(message) is { } runId ? logger.BeginRunScope(runId) : null;
        try
        {
            // mandatory: a message that no queue takes is an error, not a message that quietly disappears.
            await channel.BasicPublishAsync(
                Topology.Exchange,
                routingKey: message.Type,
                mandatory: true,
                PersistentJson(message.Id.ToString(), message.Type),
                Encoding.UTF8.GetBytes(message.Payload),
                cancellationToken);
        }
        catch (PublishException exception)
        {
            // RabbitMQ refused this message. It waits, so that it does not block the messages behind it. It is never given up:
            // the queue may only be missing, and is declared again below.
            logger.LogError(
                exception, "RabbitMQ refused outbox message {MessageId}: {Type} {Payload}. Trying again in {Delay}.",
                message.Id, message.Type, message.Payload, _pauseAfterRefusal);
            message.PublishAfter = now + _pauseAfterRefusal;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await DeclareQueuesAsync(channel, cancellationToken);
            return true;
        }

        db.OutboxMessages.Remove(message);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Published outbox message {MessageId}: {Type} {Payload}", message.Id, message.Type, message.Payload);

        return true;
    }

    // Only for the log. The publisher itself does not need to understand the messages.
    private static Guid? RunIdOf(OutboxMessage message)
    {
        try
        {
            return JsonSerializer.Deserialize<ReconciliationRequested>(message.Payload, JsonSerializerOptions.Web)?.RunId;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
