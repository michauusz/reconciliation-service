namespace Reconciliation.Application.Suppliers;

public interface ISupplierRepository
{
    Task<bool> ExistsAsync(Guid supplierId, CancellationToken cancellationToken);
}
