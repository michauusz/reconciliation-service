using System.Reflection;
using Reconciliation.Application.Common;
using Reconciliation.Application.Documents;
using Reconciliation.Application.Runs;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Application;

/// <summary>
/// One run and its documents in memory. Like a database, it gives every attempt a fresh copy of what was last saved,
/// so changes that were made but not saved are really lost.
/// </summary>
internal sealed class InMemoryStore(ReconciliationRun newRun) : IReconciliationRunRepository, IDocumentReader
{
    private readonly List<ReconciliationResult> _unsaved = [];
    private ReconciliationRun? _loaded;

    /// <summary>The run as it was last saved.</summary>
    public ReconciliationRun Run { get; private set; } = newRun;

    public List<Invoice> Invoices { get; } = [];

    public List<PurchaseOrder> Orders { get; } = [];

    public List<ReconciliationResult> Results { get; } = [];

    /// <summary>Called with the number of the save, before anything is saved.</summary>
    public Action<int> BeforeSave { get; set; } = _ => { };

    /// <summary>Called once, after the first of the two lists of documents was read.</summary>
    public Action? BetweenLists { get; set; }

    public int Saves { get; private set; }

    public Task<ReconciliationRun?> FindAsync(Guid runId, CancellationToken cancellationToken)
    {
        _unsaved.Clear();
        _loaded = runId == Run.Id ? Copy(Run) : null;
        return Task.FromResult(_loaded);
    }

    public void Add(ReconciliationRun added) => throw new NotSupportedException();

    public void AddResults(IEnumerable<ReconciliationResult> results) => _unsaved.AddRange(results);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        BeforeSave(++Saves);
        Run = Copy(_loaded!);
        Results.AddRange(_unsaved);
        _unsaved.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> GetUnprocessedInvoiceIdsAsync(ReconciliationRun run, CancellationToken cancellationToken) =>
        ListIds(Invoices
            .Where(i => i.IssueDate >= run.PeriodFrom && i.IssueDate <= run.PeriodTo && Results.All(r => r.InvoiceId != i.Id))
            .Select(i => i.Id));

    public Task<IReadOnlyList<Guid>> GetUnprocessedOrderIdsWithoutInvoiceAsync(ReconciliationRun run, CancellationToken cancellationToken) =>
        ListIds(Orders
            .Where(o => Invoices.All(i => i.PurchaseOrderNumber != o.Number) && Results.All(r => r.PurchaseOrderId != o.Id))
            .Select(o => o.Id));

    public Task<IReadOnlyList<InvoiceHeader>> GetPossibleDuplicatesAsync(ReconciliationRun run, CancellationToken cancellationToken)
    {
        var keys = Invoices
            .Where(i => i.IssueDate >= run.PeriodFrom && i.IssueDate <= run.PeriodTo)
            .Select(i => (i.SupplierId, i.Number))
            .ToHashSet();
        return List(Invoices.Where(i => keys.Contains((i.SupplierId, i.Number))).Select(i => i.ToHeader()));
    }

    public Task<IReadOnlyList<Invoice>> GetInvoicesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        List(Invoices.Where(i => ids.Contains(i.Id)));

    public Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        List(Orders.Where(o => ids.Contains(o.Id)));

    public Task<IReadOnlyList<PurchaseOrder>> GetOrdersByNumberAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        List(Orders.Where(o => numbers.Contains(o.Number)));

    private Task<IReadOnlyList<Guid>> ListIds(IEnumerable<Guid> ids)
    {
        var list = List(ids);
        BetweenLists?.Invoke();
        BetweenLists = null;
        return list;
    }

    public static ConcurrencyException Conflict() => new(new InvalidOperationException());

    private static ReconciliationRun Copy(ReconciliationRun run) =>
        (ReconciliationRun)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(run, null)!;

    private static Task<IReadOnlyList<T>> List<T>(IEnumerable<T> items) => Task.FromResult<IReadOnlyList<T>>(items.ToList());
}
