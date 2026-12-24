using Reconciliation.Domain.Common;

namespace Reconciliation.Domain.PurchaseOrders;

/// <summary>An order placed with a supplier. Its total is the net sum of its lines.</summary>
public sealed class PurchaseOrder
{
    public const int MaxNumberLength = 50;

    private readonly List<DocumentLine> _lines = [];
    private readonly decimal _totalAmount;

    // Takes plain values only, so a persistence layer can rebuild an order without calling Create.
    private PurchaseOrder(Guid id, string number, Guid supplierId, DateOnly orderDate, string currency, decimal totalAmount)
    {
        Id = id;
        Number = number;
        SupplierId = supplierId;
        OrderDate = orderDate;
        Currency = currency;
        _totalAmount = totalAmount;
    }

    public Guid Id { get; }

    /// <summary>Business number of the order, unique across all orders. Always upper case, see <see cref="NormalizeNumber"/>.</summary>
    public string Number { get; }

    public Guid SupplierId { get; }

    public DateOnly OrderDate { get; }

    /// <summary>One currency for the whole document: the total and all lines.</summary>
    public string Currency { get; }

    /// <summary>Net total of all lines.</summary>
    public Money TotalAmount => new(_totalAmount, Currency);

    /// <summary>In no particular order once loaded from the database. Compare lines by content, not by position.</summary>
    public IReadOnlyList<DocumentLine> Lines => _lines;

    public static PurchaseOrder Create(
        string number, Guid supplierId, DateOnly orderDate, string currency, IReadOnlyCollection<DocumentLine> lines)
    {
        if (supplierId == Guid.Empty)
        {
            throw new DomainException("A purchase order needs a supplier.");
        }

        if (lines.Count == 0)
        {
            throw new DomainException("A purchase order needs at least one line.");
        }

        var total = new Money(lines.Sum(l => l.Amount), currency);

        var order = new PurchaseOrder(
            Guid.CreateVersion7(), NormalizeNumber(number), supplierId, orderDate, total.Currency, total.Amount);
        order._lines.AddRange(DocumentLine.CopyAll(lines));

        return order;
    }

    /// <summary>
    /// The one spelling of order numbers, used on orders and on the invoices that reference them, so that
    /// "po-1" and "PO-1" are the same order. After this, numbers are compared character by character,
    /// both here and in the database.
    /// </summary>
    public static string NormalizeNumber(string number) =>
        Text.Required(number, MaxNumberLength, "Purchase order number").ToUpperInvariant();
}
