-- Run it on the sample database (tools/Reconciliation.DataGenerator) after one completed run for the whole year 2025.
-- Copies the results of that run into the weeks before it, as if the same year had been reconciled every week, until there are
-- 50 runs. Started again, it adds only what is missing. The copies are older than the real run, so new runs stay the newest ones.
SET NOCOUNT ON; SET XACT_ABORT ON;

DECLARE @Runs TABLE (Id uniqueidentifier, StartedAt datetimeoffset);
INSERT INTO @Runs
SELECT Id, StartedAt
FROM ReconciliationRuns
WHERE Status = 'Completed' AND MatchedCount > 0 AND SupplierId IS NULL AND PeriodFrom = '2025-01-01' AND PeriodTo = '2025-12-31';

DECLARE @Source uniqueidentifier = (SELECT TOP (1) Id FROM @Runs ORDER BY StartedAt DESC);
IF @Source IS NULL THROW 50000, 'There is no completed run for 2025-01-01 to 2025-12-31 and all suppliers. Request one first.', 1;
DECLARE @Week int = (SELECT COUNT(*) FROM @Runs);

WHILE @Week < 50
BEGIN
    DECLARE @Copy uniqueidentifier = NEWID();
    BEGIN TRANSACTION;

    INSERT INTO ReconciliationRuns
        (Id, RequestedAt, PeriodFrom, PeriodTo, SupplierId, Status, Progress, StartedAt, FinishedAt, FailureReason,
         LeaseId, LeaseExpiresAt, FailedAttempts, MatchedCount, AmountMismatchCount, MissingOrderCount, MissingInvoiceCount,
         DuplicateCount, CurrencyMismatchCount)
    SELECT @Copy, DATEADD(week, -@Week, RequestedAt), PeriodFrom, PeriodTo, SupplierId, Status, Progress,
           DATEADD(week, -@Week, StartedAt), DATEADD(week, -@Week, FinishedAt), FailureReason, NULL, NULL, 0,
           MatchedCount, AmountMismatchCount, MissingOrderCount, MissingInvoiceCount, DuplicateCount, CurrencyMismatchCount
    FROM ReconciliationRuns
    WHERE Id = @Source;

    INSERT INTO ReconciliationResults (Id, RunId, InvoiceId, PurchaseOrderId, Status, Difference, Reason)
    SELECT NEWID(), @Copy, InvoiceId, PurchaseOrderId, Status, Difference, Reason
    FROM ReconciliationResults
    WHERE RunId = @Source;

    COMMIT;
    SET @Week += 1;
END;

UPDATE STATISTICS ReconciliationResults WITH FULLSCAN;
UPDATE STATISTICS ReconciliationRuns WITH FULLSCAN;
SELECT COUNT(*) AS Results FROM ReconciliationResults;
