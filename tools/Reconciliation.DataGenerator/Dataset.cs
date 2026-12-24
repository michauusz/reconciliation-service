using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.DataGenerator;

/// <summary>Generated documents together with the results a correct reconciliation must give for them.</summary>
public sealed record Dataset(
    IReadOnlyList<Supplier> Suppliers,
    IReadOnlyList<PurchaseOrder> Orders,
    IReadOnlyList<Invoice> Invoices,
    IReadOnlyDictionary<ResultStatus, int> ExpectedResults);
