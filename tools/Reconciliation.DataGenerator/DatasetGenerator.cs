using System.Globalization;
using Bogus;
using Reconciliation.Domain.Common;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.DataGenerator;

/// <summary>
/// Makes orders and invoices for one year with a known number of problems of each kind (about 7%).
/// The same seed gives the same documents; only their ids differ.
/// </summary>
public sealed class DatasetGenerator
{
    public static readonly DateOnly PeriodFrom = new(2025, 1, 1);
    public static readonly DateOnly PeriodTo = new(2025, 12, 31);

    private const decimal VatRate = 0.23m;
    private const int MaxDaysToInvoice = 30;

    private static readonly string[] _currencies = ["EUR", "PLN", "USD"];
    private static readonly string[] _countries = ["PL", "DE", "CZ", "SE", "NL"];

    private readonly Faker _faker;
    private int _invoiceNumber;

    private DatasetGenerator(int seed) => _faker = new Faker { Random = new Randomizer(seed) };

    public static Dataset Generate(int supplierCount, int orderCount, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(supplierCount, 2); // "order of another supplier" needs another one
        ArgumentOutOfRangeException.ThrowIfLessThan(orderCount, 100); // below that, 1% rounds down to nothing

        return new DatasetGenerator(seed).Generate(supplierCount, orderCount);
    }

    private Dataset Generate(int supplierCount, int orderCount)
    {
        var onePercent = orderCount / 100;
        var missingInvoices = 2 * onePercent;
        var amountMismatches = 2 * onePercent;
        var currencyMismatches = onePercent;
        var roundingDifferences = onePercent; // within the tolerance, so they still count as matched
        var duplicates = onePercent;
        var missingOrders = onePercent;

        var suppliers = Enumerable.Range(0, supplierCount)
            .Select(_ => Supplier.Create(_faker.Company.CompanyName(), _faker.PickRandom(_countries)))
            .ToList();
        var orders = Enumerable.Range(1, orderCount).Select(n => NewOrder(n, suppliers)).ToList();

        // Orders are random already, so consecutive slices are as good as a random choice.
        var queue = new Queue<PurchaseOrder>(orders.Skip(missingInvoices));
        var invoices = new List<Invoice>(orderCount);

        invoices.AddRange(Take(queue, amountMismatches).Select(o => InvoiceFor(o, WithDifferentPrices(o.Lines))));
        invoices.AddRange(Take(queue, currencyMismatches).Select(o => InvoiceFor(o, o.Lines, currency: OtherCurrency(o.Currency))));
        invoices.AddRange(Take(queue, roundingDifferences)
            .Select(o => InvoiceFor(o, [.. o.Lines, new DocumentLine("Rounding", 1, 0.01m)])));

        var exact = Take(queue, queue.Count).Select(o => InvoiceFor(o, o.Lines)).ToList();
        invoices.AddRange(exact);
        invoices.AddRange(exact.Take(duplicates).Select(SentAgain));
        invoices.AddRange(orders.TakeLast(missingOrders).Select((o, i) => WithoutMatchingOrder(o, i, suppliers)));

        return new Dataset(suppliers, orders, invoices, new Dictionary<ResultStatus, int>
        {
            [ResultStatus.Matched] = orderCount - missingInvoices - amountMismatches - currencyMismatches,
            [ResultStatus.AmountMismatch] = amountMismatches,
            [ResultStatus.MissingOrder] = missingOrders,
            [ResultStatus.MissingInvoice] = missingInvoices,
            [ResultStatus.Duplicate] = duplicates,
            [ResultStatus.CurrencyMismatch] = currencyMismatches,
        });
    }

    private PurchaseOrder NewOrder(int number, List<Supplier> suppliers)
    {
        var lines = Enumerable.Range(0, _faker.Random.Int(1, 4))
            .Select(_ => new DocumentLine(
                _faker.Commerce.ProductName(),
                _faker.Random.Int(1, 50),
                Math.Round(_faker.Random.Decimal(5m, 500m), 2)))
            .ToList();

        // Leave room at the end of the year, so that every invoice falls in the same period as its order.
        var lastOrderDay = PeriodTo.DayNumber - PeriodFrom.DayNumber - MaxDaysToInvoice;

        return PurchaseOrder.Create(
            string.Create(CultureInfo.InvariantCulture, $"PO-2025-{number:D6}"),
            _faker.PickRandom(suppliers).Id,
            PeriodFrom.AddDays(_faker.Random.Int(0, lastOrderDay)),
            _faker.PickRandom(_currencies),
            lines);
    }

    private Invoice InvoiceFor(PurchaseOrder order, IReadOnlyCollection<DocumentLine> lines, string? currency = null) =>
        NewInvoice(NextInvoiceNumber(), order.SupplierId, order.Number, InvoiceDateFor(order), currency ?? order.Currency, lines);

    /// <summary>The same invoice sent again, sometimes on the same day, sometimes typed differently.</summary>
    private Invoice SentAgain(Invoice original, int index)
    {
        var date = original.IssueDate.AddDays(index % 2 == 0 ? 0 : _faker.Random.Int(1, 10));

        return NewInvoice(
            index % 3 == 0 ? original.Number.ToLowerInvariant() : original.Number,
            original.SupplierId,
            original.PurchaseOrderNumber,
            date > PeriodTo ? PeriodTo : date,
            original.Currency,
            original.Lines);
    }

    /// <summary>In turn: no order number, a number that does not exist, an order of another supplier.</summary>
    private Invoice WithoutMatchingOrder(PurchaseOrder order, int index, List<Supplier> suppliers)
    {
        var (supplierId, orderNumber) = (index % 3) switch
        {
            0 => (order.SupplierId, null),
            1 => (order.SupplierId, string.Create(CultureInfo.InvariantCulture, $"PO-UNKNOWN-{index:D4}")),
            _ => (_faker.PickRandom(suppliers.Where(s => s.Id != order.SupplierId)).Id, (string?)order.Number),
        };

        return NewInvoice(NextInvoiceNumber(), supplierId, orderNumber, InvoiceDateFor(order), order.Currency, order.Lines);
    }

    /// <summary>5 to 30% more or less than ordered, far outside any sensible tolerance.</summary>
    private List<DocumentLine> WithDifferentPrices(IReadOnlyCollection<DocumentLine> lines)
    {
        var change = _faker.Random.Decimal(0.05m, 0.30m) * (_faker.Random.Bool() ? 1 : -1);

        return lines.Select(l => new DocumentLine(l.Description, l.Quantity, Math.Round(l.UnitPrice * (1 + change), 2))).ToList();
    }

    private static Invoice NewInvoice(
        string number, Guid supplierId, string? orderNumber, DateOnly date, string currency, IReadOnlyCollection<DocumentLine> lines)
    {
        var vat = Math.Round(lines.Sum(l => l.Amount) * VatRate, 2, MidpointRounding.AwayFromZero);

        return Invoice.Create(number, supplierId, orderNumber, date, currency, lines, vat);
    }

    private string NextInvoiceNumber() => string.Create(CultureInfo.InvariantCulture, $"INV-2025-{++_invoiceNumber:D6}");

    private DateOnly InvoiceDateFor(PurchaseOrder order) => order.OrderDate.AddDays(_faker.Random.Int(1, MaxDaysToInvoice));

    private string OtherCurrency(string currency) => _faker.PickRandom(_currencies.Where(c => c != currency));

    private static List<PurchaseOrder> Take(Queue<PurchaseOrder> queue, int count) =>
        Enumerable.Range(0, count).Select(_ => queue.Dequeue()).ToList();
}
