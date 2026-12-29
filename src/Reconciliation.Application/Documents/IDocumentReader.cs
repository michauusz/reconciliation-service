using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Documents;

/// <summary>Loads the invoices and orders that a run compares. Nothing loaded here is ever changed.</summary>
public interface IDocumentReader
{
    /// <summary>Invoices issued in the period of the run that have no result in this run yet.</summary>
    Task<IReadOnlyList<Guid>> GetUnprocessedInvoiceIdsAsync(ReconciliationRun run, CancellationToken cancellationToken);

    /// <summary>
    /// Orders from the period of the run that have no result in this run yet and that no invoice of the same
    /// supplier mentions. Invoices of every period count: an order from 31 March may be invoiced in April.
    /// </summary>
    /// <remarks>
    /// Known limitation: the documents of a run are not read at one moment, and saved results are not taken back. If the invoice
    /// arrives while the run is working or between two attempts, the order can keep its MissingInvoice although the invoice
    /// has a result of its own. The next run is right again.
    /// </remarks>
    Task<IReadOnlyList<Guid>> GetUnprocessedOrderIdsWithoutInvoiceAsync(ReconciliationRun run, CancellationToken cancellationToken);

    /// <summary>
    /// Every invoice that has the supplier and number of an invoice from the period of the run, that invoice included.
    /// They come from all periods, because the original of a duplicate may be years old.
    /// </summary>
    Task<IReadOnlyList<InvoiceHeader>> GetPossibleDuplicatesAsync(ReconciliationRun run, CancellationToken cancellationToken);

    Task<IReadOnlyList<Invoice>> GetInvoicesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurchaseOrder>> GetOrdersByNumberAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);
}
