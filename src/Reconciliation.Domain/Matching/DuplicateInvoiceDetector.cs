using Reconciliation.Domain.Invoices;

namespace Reconciliation.Domain.Matching;

/// <summary>
/// Finds invoices that repeat another one: same supplier and same number, ignoring letter case.
/// The invoice with the earliest issue date is the original. If several share that date, one of them
/// is chosen by id: the choice is arbitrary, but always the same for the same invoices.
/// </summary>
/// <remarks>
/// Pass all invoices that could repeat each other, from every period, in one call. An original that is
/// left out (another batch, an earlier month) makes its copy look like an original.
/// </remarks>
public static class DuplicateInvoiceDetector
{
    public static IReadOnlySet<Guid> FindDuplicateIds(IEnumerable<InvoiceHeader> invoices) =>
        invoices
            .DistinctBy(i => i.Id) // the same invoice loaded twice is not its own duplicate
            .GroupBy(i => (i.SupplierId, Number: i.Number.ToUpperInvariant()))
            .SelectMany(group => group
                .OrderBy(i => i.IssueDate)
                .ThenBy(i => i.Id)
                .Skip(1)
                .Select(i => i.Id))
            .ToHashSet();
}
