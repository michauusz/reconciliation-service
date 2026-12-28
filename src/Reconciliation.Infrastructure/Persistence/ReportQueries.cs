using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Reconciliation.Application.Reports;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class ReportQueries(string connectionString) : IReportQueries
{
    /// <summary>
    /// The same document can have a result in many runs, and only the newest one counts. Finding it means sorting,
    /// so the documents of the period come first: results of other documents never reach the sort.
    /// docs/performance.md compares this with the obvious versions.
    /// </summary>
    private const string DiscrepanciesBySupplier = """
        WITH Documents AS
        (
            SELECT Id, SupplierId
            FROM Invoices
            WHERE IssueDate BETWEEN @From AND @To
            UNION ALL
            -- An order counts only until its invoice arrives. From then on the invoice has the results, and no run looks
            -- at the order again, so without this check its old "no invoice" would stay in the report for ever.
            SELECT o.Id, o.SupplierId
            FROM PurchaseOrders o
            WHERE o.OrderDate BETWEEN @From AND @To
              AND NOT EXISTS (SELECT 1 FROM Invoices i WHERE i.PurchaseOrderNumber = o.Number AND i.SupplierId = o.SupplierId)
        ),
        Ranked AS
        (
            -- Age 1 is the newest result of a document. Only finished runs: a run in progress is not the whole truth yet.
            -- The start decides, not the end: a run that was interrupted can end after a newer one, with older results.
            SELECT d.SupplierId, r.Status,
                   ROW_NUMBER() OVER (PARTITION BY d.Id ORDER BY run.StartedAt DESC, run.Id DESC) AS Age
            FROM ReconciliationRuns run
            JOIN ReconciliationResults r ON r.RunId = run.Id
            JOIN Documents d ON d.Id = COALESCE(r.InvoiceId, r.PurchaseOrderId)
            WHERE run.Status = 'Completed' AND run.PeriodFrom <= @To AND run.PeriodTo >= @From
        ),
        Counts AS
        (
            -- One row per supplier and status. The windows add up the rows of a supplier, so Ranked is read only once.
            SELECT SupplierId, Status, COUNT(*) AS Number,
                   SUM(COUNT(*)) OVER (PARTITION BY SupplierId) AS Documents,
                   SUM(CASE WHEN Status = 'Matched' THEN 0 ELSE COUNT(*) END) OVER (PARTITION BY SupplierId) AS Discrepancies,
                   ROW_NUMBER() OVER (
                       PARTITION BY SupplierId
                       ORDER BY CASE WHEN Status = 'Matched' THEN 1 ELSE 0 END, COUNT(*) DESC, Status) AS Position
            FROM Ranked
            WHERE Age = 1
            GROUP BY SupplierId, Status
        )
        -- Position 1 is the most common problem, or Matched if there is no problem.
        SELECT CAST(RANK() OVER (ORDER BY c.Discrepancies DESC) AS int) AS Rank,
               s.Id AS SupplierId, s.Name AS SupplierName, c.Documents, c.Discrepancies,
               CAST(100.0 * c.Discrepancies / c.Documents AS decimal(5, 2)) AS DiscrepancyPercent,
               CAST(100.0 * c.Discrepancies / NULLIF(SUM(c.Discrepancies) OVER (), 0) AS decimal(5, 2)) AS ShareOfAllPercent,
               NULLIF(c.Status, 'Matched') AS MostCommonProblem,
               CASE WHEN c.Status = 'Matched' THEN 0 ELSE c.Number END AS MostCommonProblemCount
        FROM Counts c
        JOIN Suppliers s ON s.Id = c.SupplierId
        WHERE c.Position = 1
        ORDER BY Rank, s.Name, s.Id
        -- RECOMPILE: a new plan every time, because one made for a short period makes a long one many times slower.
        -- MAXDOP 4: one report does not take all cores, so many reports at once are ready sooner.
        OPTION (RECOMPILE, MAXDOP 4);
        """;

    public async Task<IReadOnlyList<SupplierDiscrepancies>> GetDiscrepanciesBySupplierAsync(
        DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var parameters = new DynamicParameters();
        parameters.Add("From", from, DbType.Date);
        parameters.Add("To", to, DbType.Date);

        await using var connection = new SqlConnection(connectionString);
        var rows = await connection.QueryAsync<Row>(
            new CommandDefinition(DiscrepanciesBySupplier, parameters, cancellationToken: cancellationToken));

        return rows.Select(r => r.ToSupplier()).ToList();
    }

    // A flat row as SQL returns it: the status is text.
    private sealed class Row
    {
        public int Rank { get; init; }
        public Guid SupplierId { get; init; }
        public required string SupplierName { get; init; }
        public int Documents { get; init; }
        public int Discrepancies { get; init; }
        public decimal DiscrepancyPercent { get; init; }
        public decimal? ShareOfAllPercent { get; init; }
        public string? MostCommonProblem { get; init; }
        public int MostCommonProblemCount { get; init; }

        public SupplierDiscrepancies ToSupplier() => new(
            Rank,
            SupplierId,
            SupplierName,
            Documents,
            Discrepancies,
            DiscrepancyPercent,
            ShareOfAllPercent,
            MostCommonProblem is null ? null : Enum.Parse<ResultStatus>(MostCommonProblem),
            MostCommonProblemCount);
    }
}
