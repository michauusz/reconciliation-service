using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.UnitTests.Domain;

public sealed class SupplierTests
{
    [Fact]
    public void Name_is_trimmed_and_country_code_is_upper_case()
    {
        var supplier = Supplier.Create(" Nordic Paper ", "se");

        supplier.Name.Should().Be("Nordic Paper");
        supplier.Country.Should().Be("SE");
    }

    [Theory]
    [InlineData("", "PL")]
    [InlineData("Nordic Paper", "POL")]
    [InlineData("Nordic Paper", "P1")]
    public void Invalid_supplier_is_rejected(string name, string country)
    {
        var act = () => Supplier.Create(name, country);

        act.Should().Throw<DomainException>();
    }
}
