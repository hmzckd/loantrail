# LoanTrail

LoanTrail is a consumer loan application API built with .NET 10 and PostgreSQL, using event sourcing and CQRS. An applicant starts an application, attaches documents and submits it; a credit check scores it and either decides it or refers it to an underwriter. Nothing about an application is stored as a row that gets updated: every change is an event, and the current state is what you get when you replay them. I built it to cover what is hard about event sourcing in practice: concurrent writers on one stream, read models that miss events, rebuilding read models without downtime, changing the shape of old events, and erasing personal data from a history that never changes.

[![CI](https://github.com/hmzckd/loantrail/actions/workflows/ci.yml/badge.svg)](https://github.com/hmzckd/loantrail/actions/workflows/ci.yml)

## What it includes

- A small event store of its own on one PostgreSQL table, with optimistic concurrency through an expected version and `UNIQUE (stream_id, version)` (shown first with a failing test)
- The business rules as a pure decider (`Decide`, `Evolve`) in a separate project with no dependencies, tested as given events, when command, then events
- Subscriptions that read events in commit order with `pg_snapshot_xmin`, so a slow transaction cannot make a read model skip an event (shown first with a failing test)
- Read models updated in the same transaction as their checkpoint, and reactors that call the credit bureau and send notifications at least once and idempotently
- Underwriter decisions that require `If-Match` (`428` without it, `412` when the application changed)
- Every application readable as it was at any time or version, plus its full history with who did what and why
- Read models rebuilt into a new table generation behind a view while the old one keeps answering, and new read models that build themselves from the first event
- Event schema changes with a schema version and upcasters, without rewriting stored events
- KVKK erasure by crypto-shredding: personal data encrypted with a key per application, found through a keyed hash of the national identity number, and erased by deleting the key
- BenchmarkDotNet measurements of loading 10 to 10,000 event streams, which decided against snapshots
- Integration tests on real PostgreSQL with Testcontainers, and CI that also builds and starts the Docker images

## How it fits together

```mermaid
flowchart LR
    client([HTTP client])

    subgraph api [LoanTrail.Api]
        commands[Commands<br/>start, documents, submit,<br/>withdraw, approve, reject]
        reads[Reads<br/>state, as of, history]
        subs[Subscription host]
        lists[Lists and reports]
        privacy[Erasure requests]
    end

    domain[[LoanTrail.Domain<br/>Decide and Evolve]]
    events[(events.events<br/>append only)]
    readdb[(read schema<br/>projections, checkpoints)]
    keys[(privacy schema<br/>keys, national id index)]
    bureau[LoanTrail.CreditBureau]

    client --> commands
    client --> reads
    client --> lists
    client --> privacy
    commands --> domain
    commands -->|append with expected version| events
    reads -->|replay| events
    events -->|in commit order| subs
    subs -->|projections| readdb
    subs -->|credit check reactor| bureau
    subs -->|record credit score| events
    lists --> readdb
    events -.->|decrypt applicant| keys
    privacy -->|PersonalDataErased, delete keys| keys
```

A command reads the application's events, folds them into the current state, asks the decider for new events and appends them with the version it read. Reads of a single application always come from the events, so they are never stale. Lists and reports come from projections, which a background host keeps up to date a few hundred milliseconds behind.

## How an application moves

```mermaid
stateDiagram-v2
    [*] --> Draft: ApplicationStarted
    Draft --> Draft: DocumentAttached
    Draft --> Submitted: ApplicationSubmitted (identity and income proof attached)
    Submitted --> Approved: score from 1500 and installment up to 35% of income
    Submitted --> Rejected: score below 1100 or installment over 50% of income
    Submitted --> InReview: anything else (ApplicationReferred)
    InReview --> Approved: underwriter approves, may lower the amount
    InReview --> Rejected: underwriter rejects with a reason
    Draft --> Withdrawn
    Submitted --> Withdrawn
    InReview --> Withdrawn
```

The credit score comes from a separate fake credit bureau (`LoanTrail.CreditBureau`) that returns a fixed score per national identity number. The monthly rate is fixed at 3.49% and the installment uses the annuity formula, rounded to kuruş.

## Stack

| Area | Technology |
| --- | --- |
| API | ASP.NET Core 10 Minimal API on .NET 10, OpenAPI with Scalar |
| Database | PostgreSQL 18, Npgsql 10 and Dapper, plain SQL migrations with DbUp |
| Event store | Our own, on one `events.events` table |
| Privacy | AES-256-GCM and HMAC-SHA256 from `System.Security.Cryptography` |
| Tests | xUnit v3, WebApplicationFactory, Testcontainers, FakeTimeProvider |
| Measurements | BenchmarkDotNet |
| CI | GitHub Actions: tests, then building and starting the Docker images and running one application through them |

## Repository layout

```text
.
├── src/
│   ├── LoanTrail.Domain/        commands, events, state and the decider; no dependencies
│   ├── LoanTrail.Api/           HTTP API, event store, subscriptions, projections, reactors, privacy
│   └── LoanTrail.CreditBureau/  fake credit bureau that returns a fixed score per national id
├── tests/
│   ├── LoanTrail.Domain.Tests/  given, when, then tests of the decider
│   └── LoanTrail.Api.Tests/     integration tests against real PostgreSQL
├── benchmarks/                  BenchmarkDotNet: folding and loading streams of 10 to 10,000 events
├── tools/                       seed-demo-applications.sql: 20,000 old-format applications for demos
├── docs/adr/                    architecture decision records
├── GLOSSARY.md                  terms used in the code
├── Dockerfile                   one build, two images: api and bureau
└── compose.yaml                 PostgreSQL, plus the API and the bureau with the app profile
```

## Run with Docker

Docker Desktop is the only requirement:

```powershell
docker compose --profile app up --build
```

The first build takes a few minutes.

| What | Where |
| --- | --- |
| API | `http://localhost:5100` |
| API reference (Scalar) | `http://localhost:5100/scalar` |
| Health check | `http://localhost:5100/health` |
| Credit bureau | `http://localhost:5101/scores/{nationalId}` |
| PostgreSQL | `localhost:5440` (user, password and database `loantrail`) |

The containers run in the `Development` environment, which turns on Scalar and uses the development `Privacy:IndexKey` from `appsettings.Development.json`. A real deployment leaves the environment unset and sets `Privacy__IndexKey` (32 random bytes in base64, `openssl rand -base64 32`) and the connection string from secrets. Without the key the API does not start.

`docker compose --profile app down -v` stops everything and deletes the data.

### Try it

[`src/LoanTrail.Api/LoanTrail.Api.http`](src/LoanTrail.Api/LoanTrail.Api.http) has every request in order and runs from Visual Studio, Rider or VS Code. The short version, in PowerShell:

```powershell
$api = "http://localhost:5100/api/applications"
$body = @{ firstName = "Elif"; lastName = "Kara"; nationalId = "23456789060"; email = "elif@example.com";
           monthlyIncome = 60000; amount = 100000; termMonths = 12 } | ConvertTo-Json
$id = (Invoke-RestMethod $api -Method Post -ContentType "application/json" -Body $body).id
"Identity", "IncomeProof" | ForEach-Object {
    Invoke-RestMethod "$api/$id/documents" -Method Post -ContentType "application/json" `
        -Body (@{ type = $_; fileName = "$_.pdf" } | ConvertTo-Json) | Out-Null }
Invoke-RestMethod "$api/$id/submit" -Method Post | Out-Null
Start-Sleep 1
Invoke-RestMethod "$api/$id"
Invoke-RestMethod "$api/$id/history"
Invoke-RestMethod "$api/${id}?atVersion=3"
```

The bureau gives this national identity number a score of 1576 and the installment is 17% of the income, so the application is approved automatically. `?atVersion=3` shows it as it was with both documents attached, before it was submitted.

To see a rebuild or the one-time encryption of old events with some volume, load 20,000 applications in the old event format:

```powershell
Get-Content tools/seed-demo-applications.sql | docker compose exec -T postgres psql -U loantrail -d loantrail
```

The API encrypts their personal data the next time it starts, then `POST /api/admin/projections/application-summaries/rebuild` replays all of them into a new generation of the list while the old one keeps answering.

## Develop locally

With the .NET 10 SDK installed, start only PostgreSQL and run the two processes from the source:

```powershell
docker compose up -d --wait
dotnet run --project src/LoanTrail.CreditBureau
dotnet run --project src/LoanTrail.Api
```

The API listens on `http://localhost:5100`, applies migrations, encrypts any personal data still stored as plain text and then starts serving.

## Checks

The tests need the .NET 10 SDK and a running Docker, because they start their own PostgreSQL containers:

```powershell
dotnet test
```

They cover the decider rule by rule, two writers racing on one stream, a transaction that commits late while the projection runs, the credit bureau going down and coming back, stale `If-Match` values, reads as of a time and a version, rebuilds while the list keeps answering, old events read through upcasters, encryption at rest, erasure across all of an applicant's applications, and old plain-text events encrypted on start.

The benchmarks need the compose PostgreSQL and take about seven minutes:

```powershell
dotnet run -c Release --project benchmarks/LoanTrail.Benchmarks -- --filter "*"
```

| Events in the stream | Fold in memory | Load from PostgreSQL |
| ---: | ---: | ---: |
| 10 | 0.76 µs | 1.31 ms |
| 100 | 8.5 µs | 1.76 ms |
| 1,000 | 87 µs | 5.93 ms |
| 10,000 | 0.90 ms | 62.3 ms |

The longest real application has 8 events, so there are no snapshots (ADR 0007).

## API overview

Errors are `application/problem+json` (RFC 9457) with a `code` field.

| Endpoint | Purpose |
| --- | --- |
| `POST /api/applications` | Start an application: applicant, `amount` (10,000 to 2,000,000 TL), `termMonths` (3 to 36). Returns `201`, `Location` and `ETag` |
| `POST /api/applications/{id}/documents` | Attach `Identity` or `IncomeProof` by file name |
| `POST /api/applications/{id}/submit` | Send it for a decision; both documents are required |
| `POST /api/applications/{id}/withdraw` | Withdraw before a decision, with an optional `reason` |
| `POST /api/applications/{id}/approve` | Underwriter approval of a referred application, optionally a lower `approvedAmount`. Needs `If-Match` and `X-Underwriter-Id` |
| `POST /api/applications/{id}/reject` | Underwriter rejection with a `reason`. Needs `If-Match` and `X-Underwriter-Id` |
| `GET /api/applications/{id}` | Current state from the events, with `ETag`. `?asOf=` (time with offset) or `?atVersion=` for an earlier state |
| `GET /api/applications/{id}/history` | Every event with its time, actor, correlation id and causation id |
| `GET /api/applications?status=&limit=` | List from the projection, newest change first |
| `GET /api/reports/decisions?from=&to=` | Decisions per Istanbul day: automatic approvals and rejections, referrals, underwriter decisions and the approved amount |
| `GET /api/admin/projections` | Every subscription, its checkpoint, generation and how many events it is behind |
| `POST /api/admin/projections/{name}/rebuild` | Rebuild a projection into a new generation (`202`); reactors cannot be rebuilt |
| `POST /api/privacy/erasure-requests` | Erase the personal data of all finished applications of a `nationalId` |
| `GET /health` | PostgreSQL status |

| Status | When |
| --- | --- |
| `400` | Invalid input, for example an invalid national identity number, an amount out of range or a malformed `If-Match` |
| `404` | Unknown application or version, unknown projection |
| `409` | The rules say no: wrong state, missing documents, an amount above the request, an open application in an erasure request, or another request changed the application at the same time |
| `412` | `If-Match` does not match the current version |
| `428` | `If-Match` is missing on an underwriter decision |
| `503` | A report that is still being built for the first time |

## Design decisions

Each decision has a short record in [`docs/adr/`](docs/adr/) with its reasons and consequences.

| ADR | Decision |
| --- | --- |
| [0001](docs/adr/0001-store-loan-applications-as-events.md) | Store loan applications as a sequence of events |
| [0002](docs/adr/0002-own-event-store-on-postgres.md) | A small event store of our own on PostgreSQL instead of a product |
| [0003](docs/adr/0003-read-events-in-commit-order.md) | Subscriptions read events in commit order, using transaction ids |
| [0004](docs/adr/0004-rebuild-projections-into-a-new-generation.md) | Rebuild projections into a new table generation and switch a view |
| [0005](docs/adr/0005-upcast-old-events-when-reading.md) | Change event schemas with a schema version and upcasters, never by rewriting events |
| [0006](docs/adr/0006-erase-personal-data-by-deleting-its-key.md) | Erase personal data by deleting its key (crypto-shredding) |
| [0007](docs/adr/0007-no-snapshots-replay-every-event.md) | Load an application by replaying all of its events, without snapshots |

## Non-goals

- Authentication and roles: the underwriter is identified by a header, not a login
- Paying out the loan and everything after it: LoanTrail ends at the decision
- A real credit bureau integration: the bureau is a stand-in with fixed scores

## Roadmap

- Park a reactor event that keeps failing (a dead-letter list) so one bad application does not hold up the ones behind it
- Wake the subscriptions with PostgreSQL `LISTEN/NOTIFY` instead of polling every 250 ms
- Keep the data keys in a key management service and store only their encrypted form (envelope encryption)
- Metrics for subscription lag, load times and stream lengths
