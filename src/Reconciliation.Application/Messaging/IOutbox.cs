namespace Reconciliation.Application.Messaging;

/// <summary>
/// Messages to send. They are saved in the same transaction as the data and published later, so no run is saved without
/// its message, and there is never a message about a run that was not saved. Known limitation: once RabbitMQ has confirmed
/// a message, only RabbitMQ has it. If it loses its data, the run stays unfinished.
/// </summary>
public interface IOutbox
{
    /// <summary>Takes effect with the next SaveChangesAsync, together with all other changes.</summary>
    void Add(ReconciliationRequested message);
}
