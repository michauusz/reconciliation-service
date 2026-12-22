using Reconciliation.Domain.Common;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;

namespace Reconciliation.UnitTests;

/// <summary>Builders with sensible defaults, so each test only states what matters to it.</summary>
internal static class TestData
{
    public static readonly Guid SupplierA = new("0193f0a0-0000-7000-8000-00000000000a");
    public static readonly Guid SupplierB = new("0193f0a0-0000-7000-8000-00000000000b");

    public static PurchaseOrder Order(
        string number = "PO-1001", Guid? supplierId = null, string currency = "EUR", decimal total = 100.00m) =>
        PurchaseOrder.Create(number, supplierId ?? SupplierA, new DateOnly(2026, 3, 1), currency, [new DocumentLine("Goods", 1, total)]);

    public static Invoice Invoice(
        string number = "INV-1",
        Guid? supplierId = null,
        string? orderNumber = "PO-1001",
        string currency = "EUR",
        decimal net = 100.00m,
        decimal vat = 23.00m,
        DateOnly? issueDate = null) =>
        Reconciliation.Domain.Invoices.Invoice.Create(
            number,
            supplierId ?? SupplierA,
            orderNumber,
            issueDate ?? new DateOnly(2026, 3, 10),
            currency,
            [new DocumentLine("Goods", 1, net)],
            vat);
}
