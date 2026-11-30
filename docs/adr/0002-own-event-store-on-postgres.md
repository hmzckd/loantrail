# 2. A small event store of our own on PostgreSQL

## Status
Accepted

## Context
The event store is the core of the system: appending events with a concurrency check, reading a stream, and reading
all events in order for projections. We want every part of it to be visible and explainable.

## Decision
- Events live in one PostgreSQL table. The store is a small class that uses Npgsql and Dapper with plain SQL.
- Concurrency is checked with an expected version and protected by a unique constraint on `(stream_id, version)`.
- Schema changes are plain SQL files run by DbUp.

## Considered Options
- **Marten** (MIT, also on PostgreSQL): the most used open-source event store for .NET. It hides exactly the parts we
  want to understand (version checks, projection ordering). In production, if we did not want to maintain our own
  store, this is what we would look at first, because it runs on the same database.
- **KurrentDB** (formerly EventStoreDB): a database built only for event sourcing. It means one more server to run and
  a new database to learn, for a system that already has PostgreSQL.
- **EF Core**: the event table is insert-only and is never loaded as tracked entities, so an ORM adds little here.

## Consequences
- We maintain the store ourselves, including the subtle parts such as reading events in commit order.
- The store has no features we do not need yet (multiple stream types, snapshots, multi-tenancy).
