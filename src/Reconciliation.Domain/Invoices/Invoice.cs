using Reconciliation.Domain.Common;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.Domain.Invoices;

/// <summary>A supplier invoice. Net is the sum of the lines, gross is net plus VAT.</summary>
public sealed class Invoice
{
    private readonly List<DocumentLine> _lines;

    private Invoice(
        Guid id,
        string number,
        Guid supplierId,
        string? purchaseOrderNumber,
        DateOnly issueDate,
        Money netAmount,
        Money vatAmount,
        List<DocumentLine> lines)
    {
        Id = id;
        Number = number;
        SupplierId = supplierId;
        PurchaseOrderNumber = purchaseOrderNumber;
        IssueDate = issueDate;
        NetAmount = netAmount;
        VatAmount = vatAmount;
        GrossAmount = netAmount.Add(vatAmount);
        _lines = lines;
    }

    public Guid Id { get; }

    /// <summary>Invoice number given by the supplier. Unique only together with the supplier.</summary>
    public string Number { get; }

    public Guid SupplierId { get; }

    /// <summary>The order this invoice refers to, if the supplier provided one.</summary>
    public string? PurchaseOrderNumber { get; }

    public DateOnly IssueDate { get; }

    public Money NetAmount { get; }

    public Money VatAmount { get; }

    public Money GrossAmount { get; }

    public string Currency => NetAmount.Currency;

    public IReadOnlyList<DocumentLine> Lines => _lines;

    public static Invoice Create(
        string number,
        Guid supplierId,
        string? purchaseOrderNumber,
        DateOnly issueDate,
        string currency,
        IReadOnlyCollection<DocumentLine> lines,
        decimal vatAmount)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            throw new DomainException("An invoice needs a number.");
        }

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

        return new Invoice(
            Guid.CreateVersion7(), number.Trim(), supplierId, orderNumber, issueDate, net, new Money(vatAmount, currency), [.. lines]);
    }
}
