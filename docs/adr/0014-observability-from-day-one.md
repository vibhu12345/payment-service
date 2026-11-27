# ADR 0014: Observability from day one

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 14](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-14-observability-from-day-one)

## Context and decision

I build structured logs, OpenTelemetry traces and metrics, and health checks into the first version, instead of adding them after the first incident.

## Why

- Traces show one payment's path through the API, the Customer service and Service Bus, so a slow step is easy to find.
- Business metrics (payments processed, replayed, rejected by reason) show problems a CPU graph cannot, such as a sudden rise in limit rejections.
- Health checks let Azure restart a broken instance (liveness) and stop sending it traffic (readiness).
- OpenTelemetry is vendor-neutral: switch from one monitoring tool to another without changing code.

## Consequences

- Telemetry costs money to send and store. High-volume traces usually need sampling.
- Logs and traces can leak personal data if fields are not chosen with care.
- A readiness check that depends on the database takes every instance out of service during a database outage, which is right for payments but not for every service.

## Details

- [`src/Payments.Application/Diagnostics/PaymentsMetrics.cs`](../../src/Payments.Application/Diagnostics/PaymentsMetrics.cs)

## Further reading

[Lesson 16: Observability and Reliability](https://www.immortalbrains.com/fullstack-observability).
