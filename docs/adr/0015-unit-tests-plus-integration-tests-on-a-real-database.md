# ADR 0015: Unit tests plus integration tests on a real database

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 15](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-15-unit-tests-plus-integration-tests-on-a-real-database)

## Context and decision

| Test | What it proves | Needs |
|---|---|---|
| Fee policy tests | Fees and rounding for each rate | Nothing |
| `Payment` tests | It refuses invalid amounts, currencies and fees | Nothing |
| Handler tests with in-memory fakes | Fees by account type, limits, retry after rejection, and the final guard (a fake unit of work saves a competing payment just before commit) | Nothing |
| Integration tests | The real API, filter and SQL Server: replayed responses, 409 for a key in progress, taking over a crashed claim, no key left after a rejection, the outbox row, and 10 parallel requests with one key | Docker |

## Why

- Unit tests with in-memory fakes run in milliseconds and cover every business rule.
- Integration tests run the real API against a real SQL Server in Docker (Testcontainers), so they catch what fakes cannot: mappings, SQL, unique constraints and the filter's behaviour under a race.
- The parallel test (10 requests, one key, exactly one payment) is the only proof that "exactly once" really holds.

## Consequences

- Integration tests need Docker and take seconds, not milliseconds.
- Fakes can drift from real behaviour; that is why I test the important paths both ways.
- No end-to-end tests yet: contract tests and a few smoke tests after deployment would close that gap.

## Details

A unit test with in-memory fakes, and the parallel integration test against a real SQL Server:

- [`tests/Payments.UnitTests/ProcessPaymentHandlerTests.cs`](../../tests/Payments.UnitTests/ProcessPaymentHandlerTests.cs)

## Further reading

[Lesson 17: Testing](https://www.immortalbrains.com/fullstack-testing).
