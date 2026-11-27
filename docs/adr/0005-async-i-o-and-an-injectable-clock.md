# ADR 0005: Async I/O and an injectable clock

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 5](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-5-async-i-o-and-an-injectable-clock)

## Context and decision

I make every database, cache and HTTP call `async`, and pass a `CancellationToken` through. Time comes from `TimeProvider`, not `DateTime.UtcNow`.

## Why

- While a request waits for I/O, its thread serves other requests, so the same servers handle far more load.
- If the client disconnects, the token cancels the work that is still running.
- Tests control time with `FakeTimeProvider`: they can move the clock past a timeout instead of waiting for it.

## Consequences

- Async spreads through every signature ("async all the way"), and blocking on it with `.Result` can deadlock or starve the thread pool.
- Stack traces and debugging are a little harder to read.
- It does not make CPU-heavy work faster; it only frees threads while waiting.

## Details

- [`src/Payments.Application/Payments/ProcessPaymentHandler.cs`](../../src/Payments.Application/Payments/ProcessPaymentHandler.cs)

## Further reading

[Lesson 1: Async, Threads and Concurrency](https://www.immortalbrains.com/fullstack-async-concurrency).
