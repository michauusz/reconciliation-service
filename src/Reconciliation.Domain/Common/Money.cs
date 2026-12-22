using System.Globalization;

namespace Reconciliation.Domain.Common;

/// <summary>
/// An amount in a currency. Amounts in different currencies are never added or subtracted,
/// because that would silently produce a meaningless number.
/// </summary>
public sealed record Money
{
    public Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = NormalizeCurrency(currency);
    }

    public decimal Amount { get; }

    /// <summary>ISO 4217 code, for example EUR or PLN.</summary>
    public string Currency { get; }

    public static Money Zero(string currency) => new(0m, currency);

    public bool HasSameCurrencyAs(Money other) => Currency == other.Currency;

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount + other.Amount, Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount - other.Amount, Currency);
    }

    public override string ToString() =>
        $"{Amount.ToString("0.00", CultureInfo.InvariantCulture)} {Currency}";

    private void EnsureSameCurrency(Money other)
    {
        if (!HasSameCurrencyAs(other))
        {
            throw new DomainException($"Cannot combine {Currency} with {other.Currency}.");
        }
    }

    private static string NormalizeCurrency(string currency)
    {
        var code = currency?.Trim().ToUpperInvariant();

        if (code is not { Length: 3 } || !code.All(char.IsAsciiLetterUpper))
        {
            throw new DomainException($"'{currency}' is not a three-letter currency code.");
        }

        return code;
    }
}
