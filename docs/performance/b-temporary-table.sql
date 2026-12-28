-- Version B: the newest results are found once and kept in a temporary table.
DECLARE @From date = '2025-01-01', @To date = '2025-12-31';
DROP TABLE IF EXISTS #Latest;
CREATE TABLE #Latest
(
    SupplierId uniqueidentifier NOT NULL,
    Status nvarchar(20) COLLATE DATABASE_DEFAULT NOT NULL,
    INDEX IX_Latest CLUSTERED (SupplierId, Status)
);

WITH Ranked AS
(
    SELECT r.Status, COALESCE(i.SupplierId, o.SupplierId) AS SupplierId,
           ROW_NUMBER() OVER (
               PARTITION BY COALESCE(r.InvoiceId, r.PurchaseOrderId)
               ORDER BY run.StartedAt DESC, run.Id DESC) AS Age
    FROM ReconciliationRuns run
    JOIN ReconciliationResults r ON r.RunId = run.Id
    LEFT JOIN Invoices i ON i.Id = r.InvoiceId
    LEFT JOIN PurchaseOrders o ON o.Id = r.PurchaseOrderId AND r.InvoiceId IS NULL
    WHERE run.Status = 'Completed' AND run.PeriodFrom <= @To AND run.PeriodTo >= @From
      AND COALESCE(i.IssueDate, o.OrderDate) BETWEEN @From AND @To
      AND NOT EXISTS
      (
          SELECT 1
          FROM Invoices late
          WHERE r.InvoiceId IS NULL AND late.PurchaseOrderNumber = o.Number AND late.SupplierId = o.SupplierId
      )
)
INSERT INTO #Latest (SupplierId, Status)
SELECT SupplierId, Status FROM Ranked WHERE Age = 1
OPTION (RECOMPILE);

WITH Totals AS
(
    SELECT SupplierId, COUNT(*) AS Documents, COUNT(CASE WHEN Status <> 'Matched' THEN 1 END) AS Discrepancies
    FROM #Latest -- first time
    GROUP BY SupplierId
),
Problems AS
(
    SELECT SupplierId, Status, COUNT(*) AS Number,
           ROW_NUMBER() OVER (PARTITION BY SupplierId ORDER BY COUNT(*) DESC, Status) AS Position
    FROM #Latest -- second time
    WHERE Status <> 'Matched'
    GROUP BY SupplierId, Status
)
SELECT RANK() OVER (ORDER BY t.Discrepancies DESC) AS Rank, s.Id AS SupplierId, s.Name AS SupplierName, t.Documents, t.Discrepancies,
       CAST(100.0 * t.Discrepancies / t.Documents AS decimal(5, 2)) AS DiscrepancyPercent,
       CAST(100.0 * t.Discrepancies / NULLIF(SUM(t.Discrepancies) OVER (), 0) AS decimal(5, 2)) AS ShareOfAllPercent,
       p.Status AS MostCommonProblem, COALESCE(p.Number, 0) AS MostCommonProblemCount
FROM Totals t
JOIN Suppliers s ON s.Id = t.SupplierId
LEFT JOIN Problems p ON p.SupplierId = t.SupplierId AND p.Position = 1
ORDER BY Rank, s.Name, s.Id
OPTION (RECOMPILE);
