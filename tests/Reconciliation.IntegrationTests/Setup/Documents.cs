using Reconciliation.Domain.Common;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.IntegrationTests.Setup;

/// <summary>Single documents for tests that need special cases, which the data generator does not make.</summary>
internal static class Documents
{
    public static readonly DateOnly March1 = new(2026, 3, 1);
    public static readonly DateOnly March31 = new(2026, 3, 31);

    public static Supplier Supplier(string name = "Supplier") => Domain.Suppliers.Supplier.Create(name, "PL");

    public static PurchaseOrder Order(string number, Supplier supplier, DateOnly date, decimal total = 100m) =>
        PurchaseOrder.Create(number, supplier.Id, date, "EUR", [new DocumentLine("Goods", 1, total)]);

    public static Invoice Invoice(string number, Supplier supplier, DateOnly date, string? order = null, decimal net = 100m) =>
        Domain.Invoices.Invoice.Create(number, supplier.Id, order, date, "EUR", [new DocumentLine("Goods", 1, net)], 23m);
}
