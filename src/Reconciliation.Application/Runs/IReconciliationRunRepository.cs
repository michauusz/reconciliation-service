using Reconciliation.Application.Common;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs;

/// <summary>Write side: every change to a run goes through the domain model, never through SQL.</summary>
public interface IReconciliationRunRepository
{
    Task<ReconciliationRun?> FindAsync(Guid runId, CancellationToken cancellationToken);

    void Add(ReconciliationRun run);

    void AddResults(IEnumerable<ReconciliationResult> results);

    /// <summary>Saves everything changed in the current scope in one transaction, not only runs.</summary>
    /// <exception cref="ConcurrencyException">Another worker changed the run in the meantime. Nothing was saved.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
