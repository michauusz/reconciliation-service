using AwesomeAssertions;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.UnitTests.Domain;

public sealed class DocumentTests
{
    [Fact]
    public void Order_total_is_the_sum_of_its_lines()
    {
        var order = PurchaseOrder.Create(
            "PO-1", TestData.SupplierA, new DateOnly(2026, 1, 5), "PLN",
            [new DocumentLine("Paper", 10, 2.50m), new DocumentLine("Toner", 1, 199.99m)]);

        order.TotalAmount.Should().Be(new Money(224.99m, "PLN"));
    }

    [Fact]
    public void Line_amount_is_rounded_to_two_decimals()
    {
        new DocumentLine("Screws", 3, 0.335m).Amount.Should().Be(1.01m);
    }

    [Fact]
    public void Invoice_gross_is_net_plus_vat()
    {
        var invoice = TestData.Invoice(net: 100m, vat: 23m);

        invoice.GrossAmount.Should().Be(new Money(123m, "EUR"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_order_number_on_invoice_becomes_null(string? orderNumber)
    {
        TestData.Invoice(orderNumber: orderNumber).PurchaseOrderNumber.Should().BeNull();
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(23.005)] // would be cut off silently by a decimal(18,2) column
    public void Invalid_vat_is_rejected(decimal vat)
    {
        var act = () => TestData.Invoice(vat: vat);

        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData("", 1, 1)]
    [InlineData("Paper", 0, 1)]
    [InlineData("Paper", 1, -1)]
    [InlineData("Paper", 1.00001, 1)]
    [InlineData("Paper", 1, 0.12345)]
    public void Invalid_line_is_rejected(string description, decimal quantity, decimal unitPrice)
    {
        var act = () => new DocumentLine(description, quantity, unitPrice);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Documents_need_a_supplier()
    {
        var order = () => TestData.Order(supplierId: Guid.Empty);
        var invoice = () => TestData.Invoice(supplierId: Guid.Empty);

        order.Should().Throw<DomainException>();
        invoice.Should().Throw<DomainException>();
    }

    [Fact]
    public void Order_numbers_are_spelled_the_same_on_orders_and_invoices()
    {
        TestData.Order(number: " po-7 ").Number.Should().Be("PO-7");
        TestData.Invoice(orderNumber: "Po-7").PurchaseOrderNumber.Should().Be("PO-7");
    }

    [Fact]
    public void Documents_made_from_the_same_lines_do_not_share_them()
    {
        DocumentLine[] lines = [new("Paper", 1, 10m)];

        var order = PurchaseOrder.Create("PO-1", TestData.SupplierA, new DateOnly(2026, 1, 1), "EUR", lines);
        var invoice = Invoice.Create("INV-1", TestData.SupplierA, "PO-1", new DateOnly(2026, 1, 2), "EUR", order.Lines, 0m);

        order.Lines[0].Should().NotBeSameAs(lines[0]);
        invoice.Lines[0].Should().Be(order.Lines[0]).And.NotBeSameAs(order.Lines[0]);
    }

    [Fact]
    public void Texts_that_do_not_fit_the_database_are_rejected()
    {
        var number = new string('N', 51);
        var longText = new string('x', 201);

        Action[] tooLong =
        [
            () => TestData.Order(number: number),
            () => TestData.Invoice(number: number),
            () => TestData.Invoice(orderNumber: number),
            () => _ = new DocumentLine(longText, 1, 1m),
            () => Supplier.Create(longText, "PL"),
        ];

        tooLong.Should().AllSatisfy(create => create.Should().Throw<DomainException>());
    }

    [Fact]
    public void Texts_at_the_limit_are_accepted_and_surrounding_spaces_do_not_count()
    {
        var number = new string('N', 50);

        TestData.Order(number: $" {number} ").Number.Should().Be(number);
        TestData.Invoice(number: number, orderNumber: number).PurchaseOrderNumber.Should().Be(number);
    }

    [Fact]
    public void Document_without_lines_is_rejected()
    {
        var act = () => Invoice.Create("INV-1", TestData.SupplierA, "PO-1", new DateOnly(2026, 1, 1), "EUR", [], 0m);

        act.Should().Throw<DomainException>();
    }
}
