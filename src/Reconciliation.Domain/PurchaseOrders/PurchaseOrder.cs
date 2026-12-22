using Reconciliation.Domain.Common;

namespace Reconciliation.Domain.PurchaseOrders;

/// <summary>An order placed with a supplier. Its total is the net sum of its lines.</summary>
public sealed class PurchaseOrder
{
    private readonly List<DocumentLine> _lines;

    private PurchaseOrder(Guid id, string number, Guid supplierId, DateOnly orderDate, Money totalAmount, List<DocumentLine> lines)
    {
        Id = id;
        Number = number;
        SupplierId = supplierId;
        OrderDate = orderDate;
        TotalAmount = totalAmount;
        _lines = lines;
    }

    public Guid Id { get; }

    /// <summary>Business number of the order, unique across all orders. Always upper case, see <see cref="NormalizeNumber"/>.</summary>
    public string Number { get; }

    public Guid SupplierId { get; }

    public DateOnly OrderDate { get; }

    /// <summary>Net total of all lines.</summary>
    public Money TotalAmount { get; }

    public string Currency => TotalAmount.Currency;

    public IReadOnlyList<DocumentLine> Lines => _lines;

    public static PurchaseOrder Create(
        string number, Guid supplierId, DateOnly orderDate, string currency, IReadOnlyCollection<DocumentLine> lines)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            throw new DomainException("A purchase order needs a number.");
        }

        if (supplierId == Guid.Empty)
        {
            throw new DomainException("A purchase order needs a supplier.");
        }

        if (lines.Count == 0)
        {
            throw new DomainException("A purchase order needs at least one line.");
        }

        var total = new Money(lines.Sum(l => l.Amount), currency);

        return new PurchaseOrder(Guid.CreateVersion7(), NormalizeNumber(number), supplierId, orderDate, total, [.. lines]);
    }

    /// <summary>
    /// The one spelling of order numbers, used on orders and on the invoices that reference them.
    /// Without it "po-1" and "PO-1" could match in SQL Server but not in a C# dictionary.
    /// </summary>
    public static string NormalizeNumber(string number) => number.Trim().ToUpperInvariant();
}
