namespace Reconciliation.Infrastructure.Messaging;

/// <summary>What to do with a message after it was handled.</summary>
internal abstract record MessageAction
{
    /// <summary>Done, or nothing to do.</summary>
    public sealed record Acknowledge : MessageAction;

    /// <summary>Deliver it again after the delay.</summary>
    public sealed record Retry(TimeSpan Delay) : MessageAction;

    /// <summary>Trying again makes no sense. Keep it aside for a person to look at.</summary>
    public sealed record DeadLetter : MessageAction;
}
