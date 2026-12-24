using Reconciliation.Application.Runs;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class ReconciliationRunRepository(ReconciliationDbContext db) : IReconciliationRunRepository
{
    public void Add(ReconciliationRun run) => db.Runs.Add(run);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
