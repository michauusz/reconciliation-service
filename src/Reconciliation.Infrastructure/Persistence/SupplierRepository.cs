using Microsoft.EntityFrameworkCore;
using Reconciliation.Application.Suppliers;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class SupplierRepository(ReconciliationDbContext db) : ISupplierRepository
{
    public Task<bool> ExistsAsync(Guid supplierId, CancellationToken cancellationToken) =>
        db.Suppliers.AnyAsync(s => s.Id == supplierId, cancellationToken);
}
