# 4. Rebuild projections into a new table generation and switch a view

## Status
Accepted

## Context
A projection's table is derived data. When it is wrong (a bug in the projection, a manual change, a new column that
old rows never filled), the fix is to replay every event into it again. Replaying into the live table means emptying
it first: the application list would be empty or half-filled until the replay ends, and with many events that takes
minutes.

## Decision
- Each generational projection writes into a numbered table (`read.application_summaries_1`, `_2`, ...) and readers
  only use a view with the plain name (`read.application_summaries`).
- `read.projection_generations` keeps at most one `active` and one `building` generation per projection.
- `POST /api/admin/projections/{name}/rebuild` creates the next table and a `building` generation. It has its own
  checkpoint (`application-summaries/2`) that starts at the first event.
- The subscription host feeds both generations. A building generation is switched on only when its checkpoint has
  reached the active generation's checkpoint. The switch is one transaction: `CREATE OR REPLACE VIEW` to the new
  table, drop the old table and its checkpoint, mark the new generation active.
- Only projections can be rebuilt. Reactors (`credit-check`, `notifications`) act on the outside world; replaying them
  would call the credit bureau and send e-mails again. A rebuild request for a reactor is refused with `409`.

## Considered Options
- **Truncate and replay in place**: simplest, but the list is wrong for the whole replay.
- **Build into a table, then rename tables**: works, but renames need locks on the table readers use, and readers
  would see "table does not exist" between two renames unless everything happens in one transaction.
- **"Caught up" when a batch returns no events**: wrong when an open transaction holds back
  `pg_snapshot_xmin` (ADR 0003). The new generation would look caught up while far behind. Comparing with the active
  generation's checkpoint does not have that problem, because both generations are held back the same way.

## Consequences
- The list keeps answering from the old generation during the whole rebuild, then moves to the new one at once.
- During a rebuild every event is written twice (old and new generation), so the database does about double work for
  that projection.
- `CREATE OR REPLACE VIEW` only accepts a new table with the same columns in the same order (new columns may be added
  at the end). Removing or reordering a column needs a migration that recreates the view.
- `GET /api/admin/projections` shows each subscription's checkpoint and how many events it is behind. That number is
  the first thing to look at when the list looks out of date.
