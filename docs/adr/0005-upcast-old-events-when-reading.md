# 5. Change event schemas with a schema version and upcasters, never by rewriting events

## Status
Accepted

## Context
`ApplicationStarted` stored the applicant's name as one `fullName`. The credit bureau and official reports need the
first name and the last name as separate fields. Thousands of `ApplicationStarted` events already exist with
`fullName`, and events are never updated (ADR 0001). Simply changing the C# record reads old events with empty names,
without any error.

## Decision
- Every event row has a `schema_version` column. Rows written before this change are version 1; the column has no
  default, so every new insert has to say which version it writes.
- `EventTypeRegistry` knows the current schema version of each event type (`ApplicationStarted` is 2, the others 1)
  and an upcaster for each step (`1 -> 2`).
- When an event is read, its JSON goes through the upcasters from its stored version up to the current one before it
  is turned into a C# record. The rest of the code only ever sees the current shape.
- `ApplicationStarted` 1 -> 2 splits `fullName` at its last space: "Ayşe Nur Yılmaz" becomes "Ayşe Nur" and "Yılmaz".
  A single word becomes the first name with an empty last name.
- An event with a schema version newer than the application knows, or a missing upcaster, is an error. It is never
  read as best effort.

## Considered Options
- **Rewrite the stored events** (`UPDATE events.events SET data = ...`): one-off and fast, but it breaks the rule that
  events are the unchanged record of what happened, and a mistake in the script loses the original data.
- **A new event type** (`ApplicationStartedV2`): every projection, reactor and `Evolve` has to handle both types
  forever.
- **Copy-and-transform the whole store** into a new table: right for very large changes, far too heavy for one field.

## Consequences
- Old events stay byte for byte as they were written. The split is visible only in what the application reads.
  (Since ADR 0006 the applicant part of old `ApplicationStarted` events is encrypted once; inside the encryption it
  keeps its version 1 shape.)
- Splitting a name at the last space is a guess: "Ayşe Nur Yılmaz" could also be "Ayşe" and "Nur Yılmaz". The
  original `fullName` is still in the database if a better rule is needed later.
- Upcasting costs a JSON parse and edit on every read of an old event, including every rebuild.
- During a rolling deploy, an instance of the old version that reads a version 2 event fails loudly instead of showing
  empty names.
