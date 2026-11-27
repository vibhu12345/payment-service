# ADR 0012: Resilience on every outgoing call

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 12](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-12-resilience-on-every-outgoing-call)

## Context and decision

I call the Customer service through a typed `HttpClient` from `IHttpClientFactory`, with `AddStandardResilienceHandler`. That one line adds timeouts, retries with exponential backoff and jitter (waiting longer after each failure, with a little randomness), and a circuit breaker (which stops calling for a while after many failures).

## Why

- The handler retries short network blips, so they never reach the user.
- The circuit breaker gives a struggling service room to recover, instead of hammering it.
- The factory pools and recycles connections, so the client picks up DNS changes and does not exhaust sockets.

## Consequences

- Retries add load and latency. Without limits they can make an outage worse (a retry storm).
- Retry only safe operations. Reading a profile is safe; retrying a payment needs idempotency, which is why I need [ADR 9: idempotency filter](0009-exactly-once-with-a-claim-first-idempotency-filter.md).
- The default settings will not fit every dependency; slow ones need their own timeouts.

## Details

- [`src/Payments.Infrastructure/DependencyInjection.cs`](../../src/Payments.Infrastructure/DependencyInjection.cs)

## Further reading

[Lesson 7: Resilience](https://www.immortalbrains.com/fullstack-resilience).
