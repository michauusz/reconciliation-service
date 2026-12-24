namespace Reconciliation.Application.Messaging;

/// <summary>
/// Messages to send. They are saved in the same transaction as the data and published later, so there is
/// never a run that no worker hears about, and never a message about a run that was not saved.
/// </summary>
public interface IOutbox
{
    /// <summary>Takes effect with the next SaveChangesAsync, together with all other changes.</summary>
    void Add(ReconciliationRequested message);
}
