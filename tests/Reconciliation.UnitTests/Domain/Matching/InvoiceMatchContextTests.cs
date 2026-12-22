using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Matching;

namespace Reconciliation.UnitTests.Domain.Matching;

public sealed class InvoiceMatchContextTests
{
    [Theory]
    [InlineData("PO-1")]
    [InlineData(null)]
    public void Order_that_the_invoice_does_not_reference_is_rejected(string? referencedNumber)
    {
        var act = () => new InvoiceMatchContext(
            TestData.Invoice(orderNumber: referencedNumber), TestData.Order(number: "PO-999"), isDuplicate: false);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Order_number_spelling_does_not_matter()
    {
        var order = TestData.Order(number: "PO-1");

        var context = new InvoiceMatchContext(TestData.Invoice(orderNumber: " po-1 "), order, isDuplicate: false);

        context.Order.Should().BeSameAs(order);
    }
}
