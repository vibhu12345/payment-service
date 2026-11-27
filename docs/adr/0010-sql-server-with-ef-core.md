# ADR 0010: SQL Server with EF Core

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 10](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-10-sql-server-with-ef-core)

## Context and decision

I keep payments, outbox messages, idempotency keys and inbox messages in one SQL Server (Azure SQL) database, and map them with EF Core.

## Why

- Transactions: the payment and its outbox row commit together, or not at all.
- Unique constraints turn "never twice" into a rule the database enforces, whatever the code does.
- Exact `decimal(18,2)` money types, mature tooling, and a team that already knows it.
- EF Core removes most hand-written SQL, and `EnableRetryOnFailure` handles short Azure SQL outages (transient faults).

## Consequences

- Writes scale mainly by a bigger server (scaling up). At very high volume you would partition or shard.
- EF Core adds some overhead and can hide slow queries; you still need indexes and to read the SQL it generates.
- A document database such as Cosmos DB scales out more easily, but makes multi-row transactions and uniqueness harder.

## Details

- [`src/Payments.Infrastructure/Persistence/Configurations/PaymentConfiguration.cs`](../../src/Payments.Infrastructure/Persistence/Configurations/PaymentConfiguration.cs)

## Further reading

[Lesson 13: Data: SQL Tuning, Indexing and EF Core](https://www.immortalbrains.com/fullstack-data).
