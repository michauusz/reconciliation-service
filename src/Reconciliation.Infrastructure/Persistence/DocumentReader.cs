using Microsoft.EntityFrameworkCore;
using Reconciliation.Application.Documents;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class DocumentReader(ReconciliationDbContext db) : IDocumentReader
{
    public async Task<IReadOnlyList<Guid>> GetUnprocessedInvoiceIdsAsync(
        ReconciliationRun run, CancellationToken cancellationToken) =>
        await db.Invoices
            .Where(i => i.IssueDate >= run.PeriodFrom && i.IssueDate <= run.PeriodTo)
            .Where(i => run.SupplierId == null || i.SupplierId == run.SupplierId)
            .Where(i => !db.Results.Any(r => r.RunId == run.Id && r.InvoiceId == i.Id))
            .OrderBy(i => i.IssueDate).ThenBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetUnprocessedOrderIdsWithoutInvoiceAsync(
        ReconciliationRun run, CancellationToken cancellationToken) =>
        await db.PurchaseOrders
            .Where(o => o.OrderDate >= run.PeriodFrom && o.OrderDate <= run.PeriodTo)
            .Where(o => run.SupplierId == null || o.SupplierId == run.SupplierId)
            .Where(o => !db.Invoices.Any(i => i.SupplierId == o.SupplierId && i.PurchaseOrderNumber == o.Number))
            .Where(o => !db.Results.Any(r => r.RunId == run.Id && r.InvoiceId == null && r.PurchaseOrderId == o.Id))
            .OrderBy(o => o.OrderDate).ThenBy(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);

    // The database ignores a little more than the domain when it compares numbers (letter case, but also ß and ss).
    // That only loads a few invoices too many; DuplicateInvoiceDetector decides.
    public async Task<IReadOnlyList<InvoiceHeader>> GetPossibleDuplicatesAsync(
        ReconciliationRun run, CancellationToken cancellationToken) =>
        await db.Invoices
            .Where(i => db.Invoices.Any(inPeriod =>
                inPeriod.IssueDate >= run.PeriodFrom && inPeriod.IssueDate <= run.PeriodTo
                && (run.SupplierId == null || inPeriod.SupplierId == run.SupplierId)
                && inPeriod.SupplierId == i.SupplierId && inPeriod.Number == i.Number))
            .Select(i => new InvoiceHeader(i.Id, i.SupplierId, i.Number, i.IssueDate))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Invoice>> GetInvoicesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Invoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.PurchaseOrders.AsNoTracking().Where(o => ids.Contains(o.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PurchaseOrder>> GetOrdersByNumberAsync(
        IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        await db.PurchaseOrders.AsNoTracking().Where(o => numbers.Contains(o.Number)).ToListAsync(cancellationToken);
}
