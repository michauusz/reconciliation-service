using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Reports;

/// <param name="Suppliers">Suppliers with documents in the period, the one with the most discrepancies first.</param>
public sealed record DiscrepancyReport(DateOnly From, DateOnly To, IReadOnlyList<SupplierDiscrepancies> Suppliers);

/// <param name="Rank">Suppliers with the same number of discrepancies share a rank.</param>
/// <param name="Documents">Reconciled invoices, and orders without an invoice.</param>
/// <param name="Discrepancies">Documents with any other status than Matched.</param>
/// <param name="DiscrepancyPercent">Discrepancies among the documents of this supplier.</param>
/// <param name="ShareOfAllPercent">Part of the discrepancies of all suppliers. Null when there are none at all.</param>
/// <param name="MostCommonProblem">Null when everything matched. If two problems are equally common, the first by name.</param>
public sealed record SupplierDiscrepancies(
    int Rank,
    Guid SupplierId,
    string SupplierName,
    int Documents,
    int Discrepancies,
    decimal DiscrepancyPercent,
    decimal? ShareOfAllPercent,
    ResultStatus? MostCommonProblem,
    int MostCommonProblemCount);
