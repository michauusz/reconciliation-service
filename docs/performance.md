# Performance: the report about suppliers

`GET /api/reports/discrepancies-by-supplier?from=&to=` ranks the suppliers by discrepancies. This page compares the
obvious query with four others. The one that the API uses needs 0.6 s instead of 2.5 s for a year, and 0.2 s instead of 0.9 s for
a month. I wrote the others as scripts, to understand why, and this page also says what the best one does not solve.

## The problem

The same invoice is reconciled again and again, for example every week. Every run saves its own result, so the report must
first find the **newest result of every document**. For a year that means numbering a million rows to keep twenty thousand:

```sql
ROW_NUMBER() OVER (PARTITION BY COALESCE(r.InvoiceId, r.PurchaseOrderId) ORDER BY run.StartedAt DESC, run.Id DESC) AS Age
```

The report then needs two different sums of these newest results: the totals of a supplier, and its most common problem.

## Five versions

All five return exactly the same rows. The scripts are in [performance](performance).

| Version | Idea |
|---|---|
| [A](performance/a-cte-read-twice.sql) | A common table expression (CTE) with the newest results, read twice |
| [B](performance/b-temporary-table.sql) | The newest results once, into an indexed temporary table, which is read twice |
| [C](performance/c-one-pass.sql) | One reading. Window functions over the grouped rows give both sums |
| [D](performance/d-number-first.sql) | Like C, but the results are numbered **before** invoices and orders are joined |
| [E](performance/e-documents-first.sql) | Like C, but it **starts with the documents of the period**. Used by the API |

50 runs over one year, 1,020,000 results, 20,400 documents. Median of three runs with the data in memory, compiling included.
The API uses four cores for a report. The other columns show what happens with one and with all sixteen.

| | Year: 1 core | **4 cores** | 16 cores | Month: 1 core | **4 cores** | 16 cores |
|---|---:|---:|---:|---:|---:|---:|
| A | 4,989 ms | 2,450 ms | 9,023 ms | 1,651 ms | 948 ms | 812 ms |
| B | 2,538 ms | 1,315 ms | 4,470 ms | 798 ms | 452 ms | 413 ms |
| C | 2,407 ms | 1,295 ms | 4,415 ms | 783 ms | 475 ms | 471 ms |
| D | 1,778 ms | 576 ms | 431 ms | 1,730 ms | 592 ms | 384 ms |
| **E** | **1,796 ms** | **552 ms** | **391 ms** | **329 ms** | **165 ms** | **211 ms** |

## What the plans show

**A: a CTE is not a temporary result.** It is only a name for a piece of SQL. SQL Server puts it into the query at both
places, so the plan contains the joins, the sort of a million rows and the numbering twice.

**B: half the work.** The expensive part runs once. The index on the temporary table brought nothing measurable, because the
table has only 20,400 rows. It would matter with a much larger one.

**C: no temporary table needed.** Grouping by supplier and status leaves 299 rows, and window functions over these rows give
both sums. It is as fast as B, but it is a single statement without `tempdb`.

**D: less to carry, but only for a long period.** A, B and C join a million results with their documents and then throw 98%
away. D throws them away first and joins the 20,400 that are left. I first measured only the year and thought this was the
answer. The month shows the price: D does not know yet which documents belong to it, so it sorts all 1,020,000 results to
keep 1,871. On one core that makes it more than twice as slow as B and C.

**E: less to sort.** It lists the documents of the period first and takes only their results: 93,550 instead of 1,020,000 for
the month. For the year every result belongs to the period, so there is nothing to leave out, and E is as fast as D.

**Why are A, B and C slowest on 16 cores, for the year?** For the check "has the invoice arrived in the meantime?" SQL Server
divides the rows among the threads by the number of the order. Results of invoices have no order there, so the value is `NULL`,
and all `NULL`s go to the same thread. In version C one thread got about 1,001,000 of the 1,020,000 rows.

That explains why more cores do not help, but not why they hurt. The same happens with four threads. The difference is handing
the rows over: sixteen threads send them to one, and they stop and wait for each other all the time. The plan counts 156,000
such waits (`CXPACKET`), with four threads 13,000. This step and what is below it end after 4.0 of the 4.4 seconds, with four
threads after 0.9 of 1.3. E makes the check for the orders alone, before the results are joined.

## A plan that is reused can be a bad one

SQL Server makes a plan for the first values it sees and reuses it for the next ones. I asked for a report about an empty
period first, and then for the year. In several tries **the year took 5 to 22 s** instead of about half a second. The plan
was made for a handful of rows:

- It looks for the invoice of every order separately, 20,000 times. That was more than half of the CPU time.
- It sorts a million results with 13 MB of memory, so most of the sorting went through `tempdb`.
- It uses one core.

The query therefore ends with `OPTION (RECOMPILE)`. A new plan costs 30 to 80 ms, which is a good price for a report, but would
be a bad one for a query that runs a thousand times a second. The year after an empty period now takes 0.6 s.

The scripts need the option too. They keep the dates in variables, and without it SQL Server does not look at the values of
variables. It guesses, and the scripts would measure another plan than the one the API gets.

## Many reports at once

SQL Server gives every report all cores if nobody stops it. A single report for a year is then a little faster, but it needs
3.1 s of CPU time instead of 1.8 s, and many reports get in each other's way:

| Slowest answer of the API | All 16 cores | At most 4 (`MAXDOP 4`) |
|---|---:|---:|
| 1 report for a year | 0.5 s | 0.6 s |
| 20 at once, for a year | 9.4 to 11.0 s | 6.0 to 7.1 s |
| 20 at once, for a month | 2.5 to 3.3 s | 1.8 to 2.3 s |
| 60 at once, for a year | 30.6 s | 16.9 s |

30 seconds is also the time after which a database command is given up. In another test without the limit, 16 of 60 reports
ended with status 500. So the query says `MAXDOP 4`: one person who asks for a report does not get the whole server.

## Indexes

Added for this report and for the results of one status: `ReconciliationResults (RunId, Status, Id) INCLUDE (InvoiceId, PurchaseOrderId)`. Four cores.

| | Without | With |
|---|---:|---:|
| Report for a year / a month: logical reads | 28,837 / 26,982 | 16,989 / 15,134 |
| Report for a year / a month: time, data in memory | 0.58 s / 0.17 s | 0.53 s / 0.17 s |
| Report for a year / a month: time, data read from disk | 0.62 s / 0.28 s | 0.59 s / 0.23 s |
| `GET .../results?status=CurrencyMismatch`: logical reads / time | 1,561 / 7 ms | 858 / 2 ms |
| `GET .../results?status=Matched`: logical reads / time | 1,338 / 7 ms | 975 / 5 ms |
| Saving 20,400 results | about 440 ms | about 510 ms |
| Size for a million results | | about 100 MB |

It is no miracle for the report: the time goes into sorting, not into reading. It is worth its price because it serves two
queries, and because the wide rows of the table (they contain a text with the reason) stay out of the memory.

The other indexes, and the query each one is for:

| Index | For |
|---|---|
| `ReconciliationResults (RunId, Id)`, clustered | The pages of the results of a run |
| `ReconciliationResults (RunId, InvoiceId)` and `(RunId, PurchaseOrderId)`, unique | No result twice, and "which documents has this run done already?" |
| `Invoices (IssueDate, Id)` and `PurchaseOrders (OrderDate, Id)`, clustered | The documents of a period |
| `Invoices (SupplierId, Number)` | Duplicates |
| `Invoices (PurchaseOrderNumber)`, and `PurchaseOrders (Number)`, which is unique | The invoices of an order, and the order of an invoice |

EF Core also creates an index for every foreign key. Four of them serve no query today and only help to check the key when
the other row is deleted: `ReconciliationResults (InvoiceId)` and `(PurchaseOrderId)`, `ReconciliationRuns (SupplierId)` and
`PurchaseOrders (SupplierId)`. Without the first two, saving 20,400 results took about 360 ms instead of 510 ms. I kept them,
because a batch of 500 results does not notice the difference, but they would be the first to go if saving became the bottleneck.

## An honest conclusion

- **With little data none of this matters.** After a single run (20,400 results) the report for a year takes about 0.3 s
  with version A and 0.1 s with E, on one core. The difference grows with the number of runs, because A sorts all of them twice.
- **"Use a temporary table" is good advice, but not the best one here.** It halved the time. Not reading twice did the same
  without a temporary table, and sorting less did more than both. A temporary table is right when the parts really need
  different queries, or when SQL Server estimates the number of rows badly.
- **One measurement is not enough.** One core, many cores, a long period, a short one, a new plan, a reused one: each of them
  changed my mind once.
- **Many reports at once are still slow.** If that became a real need, I would keep finished reports for a few minutes, or let
  the worker make them, instead of buying more cores.
- **The report for a year still sorts every result.** With hundreds of runs I would stop looking for the newest result in every
  report and store it when a run completes, in a small table with one row per document.
- **"Newest" means: from the run that started last.** If two runs overlap, the one that started first can have read a document
  later. To be exact, every result would need its own time.

## Measure it yourself

SQL Server 2025 CU11 (Developer) in Docker on Windows, 16 logical cores and 7.7 GB of memory for Docker. Other computers will
give other numbers, but the order should stay the same.

1. Start everything, with sample data:

   ```
   docker compose up -d --build --wait
   ```

2. Open http://localhost:5080/scalar, request a run from `2025-01-01` to `2025-12-31` and wait until it is completed.

3. Copy the scripts into the container, add a million results, and measure. The last command takes about two
   minutes. The commands work in PowerShell and in bash:

   ```
   docker compose cp docs/performance/. sqlserver:/tmp/performance
   docker compose exec sqlserver bash -c "cd /tmp/performance && bash setup.sh"
   docker compose exec sqlserver bash -c "cd /tmp/performance && bash measure.sh"
   ```

How I measured the rest:

- **All 16 cores:** `bash measure.sh Reconciliation a-e 0`.
- **A single run:** the same script before `setup.sh`.
- **Reused plan:** the query without `RECOMPILE`, sent with `sp_executesql` like the API does, after
  `ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE`. First for an empty period, then for the year.
- **Index:** version E with `MAXDOP 4`, with the index and after dropping it. For "read from disk", `CHECKPOINT` and
  `DBCC DROPCLEANBUFFERS` before every run.
- **Saving:** one `INSERT ... SELECT` of the results of a run in a transaction that is rolled back, median of seven.
- **Many at once:** that many `curl` calls started together, three rounds, 60 only once.

To get rid of the million results, delete the database and create it again: `docker compose run --rm sample-data --reset`.
