# reconciliation-service

[![CI](https://github.com/michauusz/reconciliation-service/actions/workflows/ci.yml/badge.svg)](https://github.com/michauusz/reconciliation-service/actions/workflows/ci.yml)

Compares supplier invoices with purchase orders in the background and reports what does not match. Built with .NET 10, SQL Server and RabbitMQ.

The domain is fictional and all data is generated.

## The problem

A company orders goods from suppliers, and the suppliers send invoices. Somebody has to check that every invoice belongs to an order and has the right amount, and that every order got its invoice. For tens of thousands of documents this takes too long for one HTTP request: the client times out, nobody sees the progress, and a restart in the middle loses everything.

## The solution

The API accepts the request, answers `202 Accepted` with the address of a status page, and leaves the work to a worker. This is the Async Request-Reply pattern. The worker saves its results in batches, so it can crash at any point and another one continues.

```mermaid
flowchart LR
    client([Client])
    api[API]
    worker["Worker (one or more)"]
    db[(SQL Server)]
    queue[[RabbitMQ]]

    client -- "request, status, results, report" --> api
    api -- "run + outbox message, one transaction" --> db
    worker -- "publishes the outbox" --> queue
    queue -- "delivers the message" --> worker
    worker -- "reads documents, saves results" --> db
```

One run from the request to the result:

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant API
    participant DB as SQL Server
    participant Worker
    participant MQ as RabbitMQ

    Client->>API: POST /api/reconciliation-runs
    API->>DB: save run (Pending) and outbox message together
    API-->>Client: 202 Accepted, Location, Retry-After

    Worker->>DB: read the outbox
    Worker->>MQ: publish ReconciliationRequested
    MQ-->>Worker: confirmed
    Worker->>DB: delete the outbox message

    MQ->>Worker: deliver ReconciliationRequested
    Worker->>DB: take the lease of the run (Running)
    loop every batch of 500 documents
        Worker->>DB: save results, progress and a new lease together
    end
    Worker->>DB: Completed
    Worker->>MQ: acknowledge the message

    loop until Completed or Failed
        Client->>API: GET /api/reconciliation-runs/{id}
        API-->>Client: 200 with status, progress and counts
    end
```

Every invoice gets one result, and so does every order without an invoice:

| Result | Meaning |
|---|---|
| `Matched` | Same supplier and currency, and the net amount is within the tolerance (0.01 or 0.5%, whichever is larger) |
| `AmountMismatch` | The amounts differ by more than that |
| `CurrencyMismatch` | The order has another currency |
| `MissingOrder` | The invoice names no order, an unknown one, or one of another supplier |
| `MissingInvoice` | An order of the period without an invoice |
| `Duplicate` | The supplier has sent the same invoice number before |

Each rule for invoices is [a class of its own](src/Reconciliation.Domain/Matching/Rules), and the first one that objects decides.

## Run it

You need only [Docker](https://docs.docker.com/get-docker/).

```bash
git clone https://github.com/michauusz/reconciliation-service.git
cd reconciliation-service
docker compose up -d --build --wait
```

This starts SQL Server, RabbitMQ, the API and a worker, and creates 20,000 orders and 20,000 invoices. The first time takes a few minutes for the downloads, later it takes less than one.

Open <http://localhost:5080/scalar> to try the API in the browser, or use `curl` (in bash):

```bash
# Request a reconciliation of a year. Add "supplierId" to limit it to one supplier
curl -i http://localhost:5080/api/reconciliation-runs -H "Content-Type: application/json" \
  -d '{"periodFrom":"2025-01-01","periodTo":"2025-12-31"}'

# Follow the Location header of the answer until the status is Completed, which takes a few seconds
curl http://localhost:5080/api/reconciliation-runs/{id}

# Look at the problems
curl "http://localhost:5080/api/reconciliation-runs/{id}/results?status=AmountMismatch&page=1&pageSize=50"

# See which suppliers cause the most of them
curl "http://localhost:5080/api/reports/discrepancies-by-supplier?from=2025-01-01&to=2025-12-31"
```

The generator hides a known number of problems in the data, so the counts are always the same:

```json
"counts": { "matched": 19000, "amountMismatch": 400, "missingOrder": 200, "missingInvoice": 400, "duplicate": 200, "currencyMismatch": 200 }
```

**Try to break it.** Stop RabbitMQ, request a run, and start RabbitMQ again. The request is still accepted, the run waits as `Pending`, and then it completes:

```bash
docker compose stop rabbitmq
curl -i http://localhost:5080/api/reconciliation-runs -H "Content-Type: application/json" \
  -d '{"periodFrom":"2025-01-01","periodTo":"2025-12-31"}'
docker compose start rabbitmq
```

`docker compose logs api worker` shows the same trace id in the lines of both programs. `docker compose down` stops everything and keeps the data; add `-v` to delete it.

To run the API and the worker from an IDE instead, see the top of [docker-compose.yml](docker-compose.yml).

## Key decisions

**Why a queue and not a longer request?** A run takes seconds today and may take minutes with more data. With a queue the client gets its answer at once, a restart loses nothing, and more workers can share the runs (`docker compose up -d --scale worker=3`). The price is that the client has to ask for the result.

**Why an outbox?** Saving the run and publishing the message are two systems without a common transaction. If the program stops between them, there is a run that nobody hears about, or a message about a run that does not exist. So the API saves the message in a table, in the same transaction as the run, and the worker publishes it. The API does not even need RabbitMQ to be up.

**What if a message arrives twice?** It will: the outbox and RabbitMQ both promise "at least once". Three things make that harmless:

- A finished run is not started again.
- A running one is protected by a lease. A second worker waits, and takes over only when the lease has run out because the first one is dead.
- Every batch saves its results, the progress and the lease in one transaction, and continues with the documents that have no result yet. A unique index allows only one result per run and document.

**What if a run fails?** It is tried again after 5 seconds, 30 seconds and 2 minutes, and continues where it stopped. After that the run is `Failed` with a reason, and the message goes to a dead letter queue, where a person can look at it. A failed run stays failed. To try again, request a new one.

**Why both EF Core and Dapper?** The worker loads documents and saves results with EF Core, because it works with the domain model and needs change tracking and optimistic concurrency. The answers of the API are read with Dapper: they need no domain objects, only the columns that the client sees. The report also uses window functions and query hints, which are clearer as plain SQL.

**Why RabbitMQ.Client and not MassTransit?** New versions of MassTransit need a commercial licence, and this project should show how an outbox, retries and a dead letter queue work instead of configuring them. For the same reason MediatR stays at 12.5.0, its last version under the Apache licence.

## Performance

The report about suppliers looks for the newest result of every document. With a million results the obvious query takes 2.5 seconds for a year, and the one that the API uses takes 0.6 seconds. [docs/performance.md](docs/performance.md) compares five versions, with plans, measurements and what they did not solve.

## Project structure

| Project | Content |
|---|---|
| [Domain](src/Reconciliation.Domain) | Documents, matching rules and the states of a run. No dependencies |
| [Application](src/Reconciliation.Application) | Use cases as MediatR commands and queries, validation, interfaces |
| [Infrastructure](src/Reconciliation.Infrastructure) | EF Core, Dapper, outbox, RabbitMQ |
| [Api](src/Reconciliation.Api) | Endpoints, error responses (ProblemDetails), OpenAPI |
| [Worker](src/Reconciliation.Worker) | The process that publishes and consumes the messages |
| [Hosting](src/Reconciliation.Hosting) | What both processes share: logs and health endpoints |
| [DataGenerator](tools/Reconciliation.DataGenerator) | Creates the tables and the sample data |

`/health/live` says that a process is running, `/health/ready` that it can work: the API needs SQL Server, the worker also RabbitMQ. The logs are structured (Serilog). The request for a run and everything the worker does for it share one trace id, and all lines about a run carry its id.

## Tests

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and Docker for the integration tests.

```bash
dotnet test --solution ReconciliationService.slnx
```

- **Unit tests** check every matching rule with its edge cases, the use cases, and the API over HTTP without a database.
- **Integration tests** start a real SQL Server and RabbitMQ with Testcontainers. They run the whole flow and break it on purpose: repeated messages, a killed worker, a shutdown in the middle, a database that refuses results.
- **Architecture tests** keep the dependencies between the projects pointing inwards.

CI runs all of them, checks the formatting, starts the system with Docker Compose and does one reconciliation.

## What I would do in production

- **Authentication and authorization.** The API has none. I would add JWT with Microsoft Entra ID, and separate rights for requesting runs and for reading results.
- **Azure Service Bus instead of RabbitMQ.** It brings scheduled delivery and a dead letter queue, so the retry queues would go away. The outbox would stay. The number of workers could follow the length of the queue, for example with KEDA in Azure Container Apps.
- **Secrets in Key Vault**, read with a managed identity. The passwords in this repository are only for local containers.
- **OpenTelemetry and Application Insights.** The trace id already travels in the standard W3C format, so the traces would work across the queue. I would set alerts on the dead letter queue and on the age of the oldest `Pending` run.
- **Find lost runs.** A small job would write a new outbox message for every run that has been waiting for too long. Repeated messages are harmless already.
- **Delete or archive old results.** Every run adds its own 20,000, and the report only needs the newest result of a document.

## Known limitations

- One invoice per order. Partial invoices are reported as `AmountMismatch`, and a second full invoice with another number as `Matched`.
- Sending the same `POST` twice creates two runs. A client that retries would need an idempotency key.
- The length of a period is not limited.
- If RabbitMQ loses its data, the runs whose messages were in it stay `Pending` or `Running`. The outbox only protects a message until RabbitMQ has it.
- An invoice that arrives while a run is working can leave that run with both `MissingInvoice` for the order and a result for the invoice. The next run is right again.

## License

[MIT](LICENSE)
