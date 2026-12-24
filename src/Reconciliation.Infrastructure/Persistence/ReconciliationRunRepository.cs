using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Reconciliation.Application.Common;
using Reconciliation.Application.Runs;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class ReconciliationRunRepository(ReconciliationDbContext db) : IReconciliationRunRepository
{
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateKey = 2627;

    public Task<ReconciliationRun?> FindAsync(Guid runId, CancellationToken cancellationToken) =>
        db.Runs.SingleOrDefaultAsync(r => r.Id == runId, cancellationToken);

    public void Add(ReconciliationRun run) => db.Runs.Add(run);

    public void AddResults(IEnumerable<ReconciliationResult> results) => db.Results.AddRange(results);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateKey })
        {
            // The other worker has already saved these results, and SQL Server noticed that before the changed row version.
            throw new ConcurrencyException(exception);
        }

        // Saved results never change. Keeping thousands of them tracked would slow down every later save.
        // Only the results: the run must stay tracked, otherwise its next changes would be lost silently.
        foreach (var result in db.ChangeTracker.Entries<ReconciliationResult>().ToList())
        {
            result.State = EntityState.Detached;
        }
    }
}
