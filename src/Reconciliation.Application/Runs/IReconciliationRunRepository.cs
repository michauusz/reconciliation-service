using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs;

/// <summary>Write side: every change to a run goes through the domain model, never through SQL.</summary>
public interface IReconciliationRunRepository
{
    void Add(ReconciliationRun run);

    /// <summary>Saves everything changed in the current scope in one transaction, not only runs.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
