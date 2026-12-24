namespace Reconciliation.Domain.Common;

/// <summary>One line of a purchase order or an invoice. Amounts are net, in the document currency.</summary>
public sealed record DocumentLine
{
    public const int MaxDescriptionLength = 200;

    /// <summary>Quantities and unit prices keep up to four decimals; the line amount is rounded to two.</summary>
    public const int MaxDecimals = 4;

    public DocumentLine(string description, decimal quantity, decimal unitPrice)
    {
        if (quantity <= 0)
        {
            throw new DomainException("Line quantity must be greater than zero.");
        }

        if (unitPrice < 0)
        {
            throw new DomainException("Line unit price cannot be negative.");
        }

        // More decimals would be cut off silently when saved, and the line would no longer add up.
        if (decimal.Round(quantity, MaxDecimals) != quantity || decimal.Round(unitPrice, MaxDecimals) != unitPrice)
        {
            throw new DomainException($"Quantity and unit price can have at most {MaxDecimals} decimal places.");
        }

        Description = Text.Required(description, MaxDescriptionLength, "Line description");
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public string Description { get; }

    public decimal Quantity { get; }

    public decimal UnitPrice { get; }

    public decimal Amount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Every document keeps its own copies. EF Core tracks lines by reference, so a line object shared by
    /// two documents would be saved for only one of them, without any error.
    /// </summary>
    internal static IEnumerable<DocumentLine> CopyAll(IEnumerable<DocumentLine> lines) => lines.Select(l => l with { });
}
