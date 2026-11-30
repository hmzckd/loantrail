# LoanTrail

An event-sourced loan application API in .NET. Every change to a loan application is stored as an event; the
current state, lists and reports are built from those events.

Work in progress.

## Run locally

1. Start PostgreSQL: `docker compose up -d`
2. Run the API: `dotnet run --project src/LoanTrail.Api`
3. Check it: `curl http://localhost:5100/health`

## Checks

```bash
dotnet test
```
