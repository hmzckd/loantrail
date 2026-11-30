# 3. Subscriptions read events in commit order, using transaction ids

## Status
Accepted

## Context
Subscriptions (projections and reactors) read all events after their checkpoint. The `position` column is handed
out when a row is inserted, not when its transaction commits. If transaction A inserts position 10, transaction B
inserts position 11 and B commits first, a reader that has seen 11 moves its checkpoint past 10. When A commits,
event 10 is never read. The read model silently misses an event.

## Decision
- Every event stores the id of the transaction that wrote it: `transaction_id xid8 DEFAULT pg_current_xact_id()`.
- A subscription only reads events whose transaction has finished:
  `transaction_id < pg_snapshot_xmin(pg_current_snapshot())`. No transaction that is still running can later add an
  event below that line.
- Events are read in `(transaction_id, position)` order, and the checkpoint stores both values.

## Considered Options
- **A global lock on every append** (`pg_advisory_xact_lock`): commits happen one at a time, so position order is
  commit order. Simple, but every application in the system would wait for every other one.
- **Waiting for gaps** in the position sequence to fill, with a timeout (the approach Marten takes): gaps also
  come from rolled-back transactions, so the reader has to guess how long to wait.

## Consequences
- Any long transaction that has written something holds every subscription back until it ends, including
  transactions in other databases on the same PostgreSQL server, because transaction ids are server-wide. An
  `idle in transaction` session can stop the read models. Keep `idle_in_transaction_session_timeout` set and watch the
  subscription lag.
- Events of one transaction keep their position order, and one stream's events always come in version order.
