using Dapper;
using Microsoft.Data.SqlClient;
using Reconciliation.Application.Common;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Application.Runs.GetRun;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class ReconciliationRunQueries(string connectionString) : IReconciliationRunQueries
{
    public async Task<RunDetails?> GetRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT Id, Status, Progress, PeriodFrom, PeriodTo, SupplierId, RequestedAt, StartedAt, FinishedAt, FailureReason,
                   MatchedCount, AmountMismatchCount, MissingOrderCount, MissingInvoiceCount, DuplicateCount, CurrencyMismatchCount
            FROM ReconciliationRuns
            WHERE Id = @runId
            """;

        await using var connection = new SqlConnection(connectionString);
        var row = await connection.QuerySingleOrDefaultAsync<RunRow>(
            new CommandDefinition(sql, new { runId }, cancellationToken: cancellationToken));

        return row?.ToDetails();
    }

    public async Task<RunResults?> GetResultsAsync(GetResultsQuery query, CancellationToken cancellationToken)
    {
        // Two texts and so two cached plans: "all results" and "one status". Only constants are put together here.
        var statusFilter = query.Status is null ? "" : "AND Status = @Status";

        // The run status has to be read first. A run that is already Completed here has all its results saved,
        // so the count and the page that follow cannot miss any.
        // The page is cut from the results alone, so only its rows are joined.
        var sql = $"""
            SELECT Status FROM ReconciliationRuns WHERE Id = @RunId;

            SELECT COUNT(*) FROM ReconciliationResults WHERE RunId = @RunId {statusFilter};

            WITH Page AS
            (
                SELECT Id, Status, Reason, Difference, InvoiceId, PurchaseOrderId
                FROM ReconciliationResults
                WHERE RunId = @RunId {statusFilter}
                ORDER BY Id
                OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            )
            SELECT p.Id, p.Status, p.Reason, p.Difference,
                   COALESCE(i.Currency, o.Currency) AS Currency,
                   s.Id AS SupplierId, s.Name AS SupplierName,
                   p.InvoiceId, i.Number AS InvoiceNumber,
                   p.PurchaseOrderId, COALESCE(i.PurchaseOrderNumber, o.Number) AS PurchaseOrderNumber
            FROM Page p
            LEFT JOIN Invoices i ON i.Id = p.InvoiceId
            LEFT JOIN PurchaseOrders o ON o.Id = p.PurchaseOrderId
            JOIN Suppliers s ON s.Id = COALESCE(i.SupplierId, o.SupplierId)
            ORDER BY p.Id
            OPTION (OPTIMIZE FOR (@PageSize = 50)); -- otherwise a first call for 200 rows leaves a cached plan that scans whole tables
            """;

        var parameters = new
        {
            query.RunId,
            Status = query.Status?.ToString(), // stored as text; Dapper would send the enum as a number
            Offset = (query.Page - 1L) * query.PageSize, // long: a huge page number must not overflow
            query.PageSize,
        };

        await using var connection = new SqlConnection(connectionString);
        await using var reader = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));

        if (await reader.ReadSingleOrDefaultAsync<string>() is not { } runStatus)
        {
            return null;
        }

        var totalCount = await reader.ReadSingleAsync<int>();
        var rows = await reader.ReadAsync<ResultRow>();

        return new RunResults(
            Enum.Parse<RunStatus>(runStatus),
            new PagedResult<ResultDetails>(rows.Select(r => r.ToDetails()).ToList(), query.Page, query.PageSize, totalCount));
    }

    // Flat rows as SQL returns them: dates as DateTime and statuses as text.
    private sealed class RunRow
    {
        public Guid Id { get; init; }
        public required string Status { get; init; }
        public int Progress { get; init; }
        public DateTime PeriodFrom { get; init; }
        public DateTime PeriodTo { get; init; }
        public Guid? SupplierId { get; init; }
        public DateTimeOffset RequestedAt { get; init; }
        public DateTimeOffset? StartedAt { get; init; }
        public DateTimeOffset? FinishedAt { get; init; }
        public string? FailureReason { get; init; }
        public int MatchedCount { get; init; }
        public int AmountMismatchCount { get; init; }
        public int MissingOrderCount { get; init; }
        public int MissingInvoiceCount { get; init; }
        public int DuplicateCount { get; init; }
        public int CurrencyMismatchCount { get; init; }

        public RunDetails ToDetails() => new(
            Id,
            Enum.Parse<RunStatus>(Status),
            Progress,
            DateOnly.FromDateTime(PeriodFrom),
            DateOnly.FromDateTime(PeriodTo),
            SupplierId,
            RequestedAt,
            StartedAt,
            FinishedAt,
            FailureReason,
            new RunCounts(
                MatchedCount, AmountMismatchCount, MissingOrderCount, MissingInvoiceCount, DuplicateCount, CurrencyMismatchCount));
    }

    private sealed class ResultRow
    {
        public Guid Id { get; init; }
        public required string Status { get; init; }
        public required string Reason { get; init; }
        public decimal? Difference { get; init; }
        public required string Currency { get; init; }
        public Guid SupplierId { get; init; }
        public required string SupplierName { get; init; }
        public Guid? InvoiceId { get; init; }
        public string? InvoiceNumber { get; init; }
        public Guid? PurchaseOrderId { get; init; }
        public string? PurchaseOrderNumber { get; init; }

        public ResultDetails ToDetails() => new(
            Id,
            Enum.Parse<ResultStatus>(Status),
            Reason,
            Difference,
            Currency,
            SupplierId,
            SupplierName,
            InvoiceId,
            InvoiceNumber,
            PurchaseOrderId,
            PurchaseOrderNumber);
    }
}
