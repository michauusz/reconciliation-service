namespace Reconciliation.Infrastructure.Persistence.Configurations;

/// <summary>Column settings shared by several tables. Text lengths come from the domain, which checks them first.</summary>
internal static class Columns
{
    public const int CurrencyLength = 3;
    public const int StatusLength = 20;

    /// <summary>
    /// Compares character by character, like C# does. The default SQL Server collation treats more as equal:
    /// "PO-STRASSE" and "PO-STRAßE", for example. The database would then find an order that the domain
    /// says the invoice does not reference.
    /// </summary>
    public const string ExactMatchCollation = "Latin1_General_100_BIN2";
}
