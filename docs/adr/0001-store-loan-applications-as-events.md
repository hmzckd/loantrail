# 1. Store loan applications as a sequence of events

## Status
Accepted

## Context
A bank has to answer questions about every loan application long after the fact: who approved it, when, and what did
they see at that moment? With one row per application that is updated in place, the old values are gone after each
`UPDATE`. A separate audit table can be added, but it is written next to the real data and can drift away from it.

## Decision
- A loan application is stored as an append-only stream of events (`ApplicationStarted`, `DocumentAttached`,
  `ApplicationSubmitted`, ...). Events are never updated or deleted.
- The current state of an application is computed by applying its events in order.
- Lists and reports are read from separate read models (projections) that are built from the events and can be
  thrown away and rebuilt at any time.
- Only the loan application is event-sourced. Everything around it (read models, reports) is ordinary tables.

## Consequences
- The history is the data itself, so the audit trail cannot drift from it. The state of an application at any past
  moment can be computed.
- Read models are behind the events by a short delay (eventual consistency).
- Changing the shape of an event needs care, because old events stay as they were written.
- Personal data inside events cannot simply be deleted; it needs its own mechanism.
