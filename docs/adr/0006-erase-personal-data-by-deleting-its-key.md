# 6. Erase personal data by deleting its key (crypto-shredding)

## Status
Accepted

## Context
KVKK gives an applicant the right to have their personal data erased once it is no longer needed. In LoanTrail the
applicant's name, national identity number, e-mail and income live inside `ApplicationStarted`, and events are never
changed or deleted (ADR 0001). The decision on the application, on the other hand, has to stay: the bank must be able
to show later what it decided and why.

Deleting or editing the event would break the history, every rebuild and every point-in-time read. Copies of the
event also exist in projections and in database backups.

## Decision
- Every loan application gets its own random 256-bit key, created in the same transaction as its `ApplicationStarted`
  and kept in `privacy.data_keys`.
- Only the `applicant` part of `ApplicationStarted` is personal data. Before it is written, it is encrypted with
  AES-256-GCM and stored as `{"protected": "<base64 of nonce, tag and ciphertext>"}`. The application id is the
  associated data, so a ciphertext copied into another application does not decrypt.
- The event store calls an `IEventDataProtector` when it writes and reads events. Decryption happens before upcasting
  (ADR 0005), so the rest of the code never sees the envelope.
- To find an applicant's applications without decrypting every event, `privacy.applicant_index` holds an HMAC-SHA256 of
  the national identity number with a secret key from configuration (`Privacy:IndexKey`). A plain SHA-256 would not
  be enough: there are only about a billion valid numbers, so every one of them can be hashed in minutes.
- `POST /api/privacy/erasure-requests` erases in one transaction: it finds the applications through the index, refuses
  the whole request with `409 APPLICATION_OPEN` if any of them is still open, appends `PersonalDataErased` to each
  one, then deletes their keys and index rows.
- After that, `ApplicationStarted` still exists, but its applicant can no longer be decrypted and is read as `null`
  everywhere: current state, history, point-in-time reads and rebuilds. Projections clear the name when they see
  `PersonalDataErased`.
- Events written before this change hold the applicant as plain text. On start, before it serves requests, the
  application encrypts them once, in batches of 500, and builds their index rows. This is the only place where
  LoanTrail updates an event, and it changes only the form of the data, not what happened.

## Considered Options
- **Delete or edit the events of that applicant**: simple, but it breaks the history, and the projections and backups
  would still have the data.
- **Keep personal data outside the events** (events only hold an id that points to a `persons` table): also a good
  design, but every read of an application then needs a second store, and the event alone no longer tells what was
  asked for.
- **One key for all applications**: deleting it would erase everybody, so it does not allow erasing one person.

## Consequences
- Erasure is one small transaction no matter how many events an application has, and nothing that was ever copied out
  of the event store needs to be found and cleaned.
- An erased applicant cannot be brought back, not even by a projection rebuild or a point-in-time read. This is the
  goal, but a wrong erasure cannot be undone either.
- The keys live in the same database as the events, so a database backup holds both. A backup restored after an
  erasure would bring the data back. In a real bank the keys are kept in a key management service (KMS) and only
  their encrypted form is stored next to the data (envelope encryption), with its own retention rules.
- `Privacy:IndexKey` is a secret: the application does not start without it. If it is changed, the index has to be
  rebuilt, which means decrypting every applicant that still has a key.
- Free text such as a rejection reason or a withdrawal reason is not encrypted. Underwriters must not write personal
  data into it.
- Startup takes longer the first time, while the old plain-text events are encrypted. Events written in plain text by
  an older version that is still running during a deploy are encrypted at the next start.
- Every read of an `ApplicationStarted` costs a key lookup and a decryption.
