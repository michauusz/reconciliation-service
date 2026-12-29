namespace Reconciliation.Infrastructure.Messaging;

/// <summary>A message that is saved but not published yet. It is deleted as soon as RabbitMQ has confirmed it.</summary>
public sealed class OutboxMessage
{
    public const int MaxTypeLength = 100;
    public const int TraceParentLength = 55;

    /// <summary>Counted up by the database. Older messages are published first, but the exact order is not guaranteed.</summary>
    public long Id { get; init; }

    /// <summary>Name of the message, which is also its routing key.</summary>
    public required string Type { get; init; }

    public required string Payload { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The same as CreatedAt, or later if RabbitMQ has refused the message. The API writes it and the worker compares it with
    /// its own clock, so an API whose clock is ten minutes fast delays its runs by ten minutes.
    /// </summary>
    public DateTimeOffset PublishAfter { get; set; }

    /// <summary>The trace of the request that caused the message. See TraceContext.</summary>
    public string? TraceParent { get; init; }
}
