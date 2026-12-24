using Reconciliation.Application.Common;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.GetResults;

/// <param name="RunStatus">An empty page of a run that is not Completed does not mean that nothing was found.</param>
public sealed record RunResults(RunStatus RunStatus, PagedResult<ResultDetails> Results);

/// <param name="Difference">Invoice net minus order total, in <paramref name="Currency"/>. Null when it cannot be computed.</param>
/// <param name="Currency">Currency of the invoice, or of the order if there is no invoice.</param>
/// <param name="PurchaseOrderNumber">The number written on the invoice, or the order's own number if there is no invoice.</param>
public sealed record ResultDetails(
    Guid Id,
    ResultStatus Status,
    string Reason,
    decimal? Difference,
    string Currency,
    Guid SupplierId,
    string SupplierName,
    Guid? InvoiceId,
    string? InvoiceNumber,
    Guid? PurchaseOrderId,
    string? PurchaseOrderNumber);
