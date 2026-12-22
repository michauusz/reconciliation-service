using AwesomeAssertions;
using Reconciliation.Domain.Common;

namespace Reconciliation.UnitTests.Domain;

public sealed class MoneyTests
{
    [Fact]
    public void Currency_code_is_normalized_to_upper_case()
    {
        new Money(10m, " eur ").Currency.Should().Be("EUR");
    }

    [Theory]
    [InlineData("")]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("E1R")]
    public void Invalid_currency_code_is_rejected(string currency)
    {
        var act = () => new Money(10m, currency);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Amounts_in_the_same_currency_can_be_subtracted()
    {
        new Money(100m, "EUR").Subtract(new Money(40m, "EUR")).Should().Be(new Money(60m, "EUR"));
    }

    [Fact]
    public void Amounts_in_different_currencies_cannot_be_combined()
    {
        var act = () => new Money(100m, "EUR").Add(new Money(1m, "PLN"));

        act.Should().Throw<DomainException>().WithMessage("*EUR*PLN*");
    }
}
