namespace Reconciliation.Domain.Common;

/// <summary>One line of a purchase order or an invoice. Amounts are net, in the document currency.</summary>
public sealed record DocumentLine
{
    public DocumentLine(string description, decimal quantity, decimal unitPrice)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new DomainException("A line needs a description.");
        }

        if (quantity <= 0)
        {
            throw new DomainException("Line quantity must be greater than zero.");
        }

        if (unitPrice < 0)
        {
            throw new DomainException("Line unit price cannot be negative.");
        }

        Description = description.Trim();
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public string Description { get; }

    public decimal Quantity { get; }

    public decimal UnitPrice { get; }

    public decimal Amount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}
