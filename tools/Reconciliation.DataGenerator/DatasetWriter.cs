using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.DataGenerator;

public static class DatasetWriter
{
    private const int ChunkSize = 1_000;

    /// <summary>
    /// Saves everything or nothing. Without the transaction, a generator that was stopped in the middle would leave a part
    /// of the data, and the next start would take it for the whole.
    /// </summary>
    public static async Task SaveAsync(ReconciliationDbContext db, Dataset dataset, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await SaveInChunksAsync(db, dataset.Suppliers, cancellationToken);
        await SaveInChunksAsync(db, dataset.Orders, cancellationToken);
        await SaveInChunksAsync(db, dataset.Invoices, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // Small chunks and a cleared tracker keep memory and SaveChanges time flat.
    private static async Task SaveInChunksAsync<T>(ReconciliationDbContext db, IReadOnlyList<T> entities, CancellationToken cancellationToken)
        where T : class
    {
        foreach (var chunk in entities.Chunk(ChunkSize))
        {
            db.AddRange(chunk);
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }
    }
}
