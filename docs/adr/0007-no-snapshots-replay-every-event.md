# 7. Load an application by replaying all of its events, without snapshots

## Status
Accepted

## Context
Every command and every read of a loan application reads all of its events and folds them into the current state
(ADR 0001). Many event-sourced systems add snapshots: every N events the folded state is saved, and loading starts
from the latest snapshot and replays only the events after it. Snapshots are a common answer to "what if a stream gets
long?", but they are also a second copy of the state that has to be kept correct.

A loan application has few events: started, two documents, submitted, a credit score, sometimes a referral, a decision
and sometimes an erasure. The longest stream in the development database, after 20,000 demo applications and all the
manual tests, has 8 events:

```sql
SELECT max(version) FROM events.events;
```

## Measurements
`benchmarks/LoanTrail.Benchmarks` measures streams of one `ApplicationStarted` followed by `DocumentAttached` events:

- `Fold`: only the C# fold in memory (`LoanApplication.Fold`).
- `Load`: what every command does: read the stream from PostgreSQL, decrypt the applicant (ADR 0006), upcast
  (ADR 0005), deserialize and fold (`LoanApplicationHandler.LoadAsync`).

| Events | Fold | Load | Load allocations |
| ---: | ---: | ---: | ---: |
| 10 | 0.76 µs | 1.31 ms | 34 KB |
| 100 | 8.5 µs | 1.76 ms | 215 KB |
| 1,000 | 87 µs | 5.93 ms | 2.0 MB |
| 10,000 | 0.90 ms | 62.3 ms | 20 MB |

BenchmarkDotNet 0.15.8, .NET 10.0.15, Ubuntu 24.04 on a 4-core Intel Xeon 2.10 GHz, PostgreSQL 18 in Docker on the
same machine. Run them with:

```bash
docker compose up -d --wait
dotnet run -c Release --project benchmarks/LoanTrail.Benchmarks -- --filter "*"
```

What the numbers say:
- The fold itself is never the problem: 10,000 events fold in under a millisecond. The cost is reading and parsing
  the rows.
- Up to about 100 events the cost is almost flat: it is the round trips to PostgreSQL, not the events.
- With a snapshot every 100 events, a load would read one snapshot row and at most 99 events, so it would cost about
  as much as `Load` with 100 events (1.8 ms). A real application, with 8 events, already costs less than that.

## Decision
- No snapshots. An application is always loaded by replaying all of its events.
- Look at the decision again when `max(version)` passes 1,000 events, or when loading an application shows up as a
  noticeable part of the request time.
- If one day another kind of stream with long histories appears (for example an account with daily interest events),
  the decision is made again for that stream, with these benchmarks as the starting point.

## Considered Options
- **Snapshot every N events in a table**: makes long streams cheap, but needs a snapshot schema, a rule for when to
  write one, and a way to throw them away when the fold changes.
- **Keep folded states in memory**: fast, but every API instance has its own copy, and it still needs the same
  invalidation as a snapshot table.

## Consequences
- There is one source of truth. A change to `Evolve` or a new upcaster (ADR 0005) takes effect on the next read; with
  snapshots, every saved state built by the old code would be wrong until it is rebuilt.
- Personal data exists only inside `ApplicationStarted`. A snapshot of `LoanState` holds the applicant, so it would
  also have to be encrypted, and erasure (ADR 0006) would have to find and delete it.
- The cost of a load grows linearly with the length of the stream. That is fine for streams of tens of events and is
  measured, not guessed.
