using Reconciliation.Domain.Common;

namespace Reconciliation.Domain.Matching;

/// <summary>
/// How far an invoice amount may differ from the order amount and still count as matched.
/// The difference is accepted if it fits either limit, for example 0.01 or 0.5%.
/// </summary>
public sealed record AmountTolerance
{
    public AmountTolerance(decimal absolute, decimal percent)
    {
        if (absolute < 0 || percent < 0)
        {
            throw new DomainException("Tolerance cannot be negative.");
        }

        Absolute = absolute;
        Percent = percent;
    }

    public static AmountTolerance Exact { get; } = new(0m, 0m);

    public decimal Absolute { get; }

    public decimal Percent { get; }

    public bool IsWithin(decimal expected, decimal actual)
    {
        var difference = Math.Abs(actual - expected);

        return difference <= Absolute || difference <= Math.Abs(expected) * Percent / 100m;
    }
}
