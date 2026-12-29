using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Runs;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>Takes one message at a time. To do more runs at once, start more workers.</summary>
internal sealed class ReconciliationRequestedConsumer(
    IConnectionFactory connectionFactory,
    RunMessageHandler handler,
    IOptions<ReconciliationOptions> options,
    ILogger<ReconciliationRequestedConsumer> logger) : RabbitMqService(connectionFactory, options, logger)
{
    private sealed record Delivery(ulong Tag, string? MessageId, string? TraceParent, byte[] Body);

    protected override async Task WorkAsync(IChannel channel, CancellationToken stoppingToken)
    {
        // The client calls us back on its own thread. The messages are handed over to this method,
        // so the work is a plain loop that the host can wait for when it shuts down.
        var deliveries = Channel.CreateUnbounded<Delivery>();

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, message) => await deliveries.Writer.WriteAsync(
            new Delivery(message.DeliveryTag, message.BasicProperties.MessageId, TraceParent(message.BasicProperties), message.Body.ToArray()),
            stoppingToken);
        consumer.UnregisteredAsync += (_, _) =>
        {
            // RabbitMQ can cancel a consumer and leave the channel open: the queue was deleted, or one message took longer
            // than its consumer timeout (30 minutes). Without this the worker would wait for ever and hear nothing.
            deliveries.Writer.TryComplete(new InvalidOperationException("RabbitMQ cancelled the consumer."));
            return Task.CompletedTask;
        };
        channel.ChannelShutdownAsync += (_, reason) =>
        {
            deliveries.Writer.TryComplete(new InvalidOperationException($"The channel was closed: {reason.ReplyText}"));
            return Task.CompletedTask;
        };

        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, stoppingToken);
        await channel.BasicConsumeAsync(Topology.RequestQueue, autoAck: false, consumer, stoppingToken);

        await foreach (var delivery in deliveries.Reader.ReadAllAsync(stoppingToken))
        {
            using var step = TraceContext.Continue("Process message", delivery.TraceParent);
            var action = Read(delivery) is { } message
                ? await handler.HandleAsync(message.RunId, stoppingToken)
                : new MessageAction.DeadLetter();

            try
            {
                await ApplyAsync(channel, delivery, action, stoppingToken);
            }
            catch (PublishException)
            {
                // The new connection declares the queues again and gets the message once more.
                logger.LogError("Message {MessageId}: RabbitMQ refused the copy for the next attempt.", delivery.MessageId);
                throw;
            }
        }
    }

    // RabbitMQ delivers texts in headers as bytes.
    private static string? TraceParent(IReadOnlyBasicProperties properties) =>
        properties.Headers?.TryGetValue(TraceContext.Header, out var value) == true && value is byte[] text
            ? Encoding.UTF8.GetString(text)
            : null;

    private ReconciliationRequested? Read(Delivery delivery)
    {
        try
        {
            var message = JsonSerializer.Deserialize<ReconciliationRequested>(delivery.Body, JsonSerializerOptions.Web);
            if (message is not null && message.RunId != Guid.Empty)
            {
                return message;
            }

            logger.LogError("Message {MessageId} has no run id.", delivery.MessageId);
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Message {MessageId} cannot be read.", delivery.MessageId);
        }

        return null;
    }

    private static async Task ApplyAsync(IChannel channel, Delivery delivery, MessageAction action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case MessageAction.Acknowledge:
                await channel.BasicAckAsync(delivery.Tag, multiple: false, cancellationToken);
                break;

            case MessageAction.Retry(var delay):
                // Copy first, then acknowledge. A crash in between leaves two messages, and that is harmless.
                await channel.BasicPublishAsync(
                    exchange: "",
                    routingKey: Topology.RetryQueue(delay),
                    mandatory: true,
                    PersistentJson(delivery.MessageId ?? "", MessageTypes.ReconciliationRequested),
                    delivery.Body,
                    cancellationToken);
                await channel.BasicAckAsync(delivery.Tag, multiple: false, cancellationToken);
                break;

            case MessageAction.DeadLetter:
                await channel.BasicRejectAsync(delivery.Tag, requeue: false, cancellationToken);
                break;

            default:
                throw new InvalidOperationException($"Unknown action {action}.");
        }
    }
}
