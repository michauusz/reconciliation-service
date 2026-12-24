using System.Globalization;
using RabbitMQ.Client;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// The exchange and queues, declared by whoever connects first:
/// <code>
/// outbox -> exchange "reconciliation" -> "reconciliation-requested" -> worker
///                                               ^                       |  |
///                                               |  after the delay      |  | gave up, or unreadable
///             "reconciliation-requested.retry-5s", "...retry-30s" <-----+  +--> "reconciliation-requested.dead"
/// </code>
/// </summary>
internal static class Topology
{
    public const string Exchange = "reconciliation";
    public const string RequestQueue = "reconciliation-requested";
    public const string DeadLetterQueue = RequestQueue + ".dead";

    // RabbitMQ has no delayed delivery. A queue without a consumer does the same: its messages expire and move on.
    // The delay is part of the name, because the arguments of an existing queue cannot be changed.
    public static string RetryQueue(TimeSpan delay) =>
        string.Create(CultureInfo.InvariantCulture, $"{RequestQueue}.retry-{delay.TotalSeconds:0.###}s");

    public static async Task DeclareAsync(IChannel channel, IEnumerable<TimeSpan> retryDelays, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);

        await DeclareQueueAsync(channel, DeadLetterQueue, QuorumQueue(), cancellationToken);

        var request = MovingMessagesTo(DeadLetterQueue);
        request["x-delivery-limit"] = -1; // attempts are counted in the database; RabbitMQ must not give up on its own
        await DeclareQueueAsync(channel, RequestQueue, request, cancellationToken);
        await channel.QueueBindAsync(
            RequestQueue, Exchange, routingKey: MessageTypes.ReconciliationRequested, cancellationToken: cancellationToken);

        foreach (var delay in retryDelays.Distinct())
        {
            var retry = MovingMessagesTo(RequestQueue);
            retry["x-message-ttl"] = (long)delay.TotalMilliseconds;
            await DeclareQueueAsync(channel, RetryQueue(delay), retry, cancellationToken);
        }
    }

    /// <summary>
    /// Rejected or expired messages move to the target. "at-least-once" waits until the target has confirmed them;
    /// by default a message can be lost on the way. It requires "reject-publish".
    /// </summary>
    private static Dictionary<string, object?> MovingMessagesTo(string queue)
    {
        var arguments = QuorumQueue();
        arguments["x-dead-letter-exchange"] = "";
        arguments["x-dead-letter-routing-key"] = queue;
        arguments["x-dead-letter-strategy"] = "at-least-once";
        arguments["x-overflow"] = "reject-publish";
        return arguments;
    }

    private static Dictionary<string, object?> QuorumQueue() => new() { ["x-queue-type"] = "quorum" };

    private static Task DeclareQueueAsync(
        IChannel channel, string queue, Dictionary<string, object?> arguments, CancellationToken cancellationToken) =>
        channel.QueueDeclareAsync(
            queue, durable: true, exclusive: false, autoDelete: false, arguments, cancellationToken: cancellationToken);
}
