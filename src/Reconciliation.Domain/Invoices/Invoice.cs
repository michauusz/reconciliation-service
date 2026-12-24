using Reconciliation.Domain.Common;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.Domain.Invoices;

/// <summary>A supplier invoice. Net is the sum of the lines, gross is net plus VAT.</summary>
public sealed class Invoice
{
    public const int MaxNumberLength = 50;

    private readonly List<DocumentLine> _lines = [];
    private readonly decimal _netAmount;
    private readonly decimal _vatAmount;

    // Takes plain values only, so a persistence layer can rebuild an invoice without calling Create.
    private Invoice(
        Guid id,
        string number,
        Guid supplierId,
        string? purchaseOrderNumber,
        DateOnly issueDate,
        string currency,
        decimal netAmount,
        decimal vatAmount)
    {
        Id = id;
        Number = number;
        SupplierId = supplierId;
        PurchaseOrderNumber = purchaseOrderNumber;
        IssueDate = issueDate;
        Currency = currency;
        _netAmount = netAmount;
        _vatAmount = vatAmount;
    }

    public Guid Id { get; }

    /// <summary>Invoice number given by the supplier. Unique only together with the supplier.</summary>
    public string Number { get; }

    public Guid SupplierId { get; }

    /// <summary>The order this invoice refers to, if the supplier provided one.</summary>
    public string? PurchaseOrderNumber { get; }

    public DateOnly IssueDate { get; }

    /// <summary>One currency for the whole document: net, VAT, gross and all lines.</summary>
    public string Currency { get; }

    public Money NetAmount => new(_netAmount, Currency);

    public Money VatAmount => new(_vatAmount, Currency);

    public Money GrossAmount => NetAmount.Add(VatAmount);

    /// <summary>In no particular order once loaded from the database. Compare lines by content, not by position.</summary>
    public IReadOnlyList<DocumentLine> Lines => _lines;

    public InvoiceHeader ToHeader() => new(Id, SupplierId, Number, IssueDate);

    public static Invoice Create(
        string number,
        Guid supplierId,
        string? purchaseOrderNumber,
        DateOnly issueDate,
        string currency,
        IReadOnlyCollection<DocumentLine> lines,
        decimal vatAmount)
    {
        if (supplierId == Guid.Empty)
        {
            throw new DomainException("An invoice needs a supplier.");
        }

        if (lines.Count == 0)
        {
            throw new DomainException("An invoice needs at least one line.");
        }

        if (vatAmount < 0)
        {
            throw new DomainException("VAT cannot be negative.");
        }

        if (decimal.Round(vatAmount, 2) != vatAmount)
        {
            throw new DomainException("VAT cannot have more than two decimal places.");
        }

        var net = new Money(lines.Sum(l => l.Amount), currency);
        var orderNumber = string.IsNullOrWhiteSpace(purchaseOrderNumber) ? null : PurchaseOrder.NormalizeNumber(purchaseOrderNumber);

        var invoice = new Invoice(
            Guid.CreateVersion7(),
            Text.Required(number, MaxNumberLength, "Invoice number"),
            supplierId,
            orderNumber,
            issueDate,
            net.Currency,
            net.Amount,
            vatAmount);
        invoice._lines.AddRange(DocumentLine.CopyAll(lines));

        return invoice;
    }
}
