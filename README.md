# Transaction Ingest

## Project Overview
This is a .NET 10 console application for a take-home transaction ingestion exercise. It ingests a mocked last-24-hour transaction snapshot into SQLite using EF Core, upserts records by `TransactionId`, and records changes in an audit trail.

## Approach
The application runs a single reconciliation flow for each execution.

- Read the snapshot JSON and normalize rows before processing
- Upsert transactions by `TransactionId`
- Record inserts, updates, revocations, and finalization events in an audit table
- Revoke transactions that are still in the active 24-hour window but are missing from the latest snapshot
- Keep repeated identical runs idempotent
- Apply all changes inside one database transaction

Finalization for transactions older than 24 hours is included as an optional extension.

## Assumptions
- `TransactionId` is implemented as `string` because the sample JSON uses values like `T-1001`, even though another part of the specification says `int`
- If duplicate `TransactionId` values appear in the same snapshot, the latest timestamp is kept. If timestamps are equal, the last occurrence is used
- Card data is stored only as `CardLast4` and hashed PAN (`CardHash`) for privacy
- The input feed represents the current snapshot of transactions in the rolling last 24-hour window

## Build
```bash
dotnet restore
dotnet build TransactionIngest.sln
dotnet test
```

## Run
```bash
dotnet run --project src/TransactionIngest
```

Before running, ensure `Feed.CardHashKey` in `appsettings.json` is set to a base64-encoded 32-byte key. Generate one with: `openssl rand -base64 32`