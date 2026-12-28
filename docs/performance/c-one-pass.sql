-- Version C: no second reading and no temporary table. Window functions add up the counts of a supplier.
DECLARE @From date = '2025-01-01', @To date = '2025-12-31';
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
),
Counts AS
(
    -- One row per supplier and status. The windows add up the rows of a supplier.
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
OPTION (RECOMPILE);
