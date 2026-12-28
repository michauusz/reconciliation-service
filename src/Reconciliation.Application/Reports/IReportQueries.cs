namespace Reconciliation.Application.Reports;

/// <summary>Read side: returns exactly what the API shows, without building domain entities.</summary>
public interface IReportQueries
{
    Task<IReadOnlyList<SupplierDiscrepancies>> GetDiscrepanciesBySupplierAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
