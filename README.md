# LoanTrail

An event-sourced loan application API in .NET. Every change to a loan application is stored as an event; the
current state, lists and reports are built from those events.

Work in progress.

## Run locally

1. Start PostgreSQL: `docker compose up -d`
2. Run the fake credit bureau: `dotnet run --project src/LoanTrail.CreditBureau`
3. Run the API in a second terminal: `dotnet run --project src/LoanTrail.Api`
4. Check it: `curl http://localhost:5100/health`

## Checks

```bash
dotnet test
```
