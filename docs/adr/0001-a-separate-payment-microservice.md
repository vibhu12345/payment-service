# ADR 0001: A separate payment microservice

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 1](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-1-a-separate-payment-microservice)

## Context and decision

I make payments a separate service (a microservice: a small service that owns one business capability and its own data), with its own database and its own deployments. Other services talk to it only through its API and its events.

## Why

- Payments have their own rules, data and compliance needs (card and banking regulations). Keeping them in one place limits who can touch payment data, and how much of the system an audit must cover.
- I can deploy, scale and protect payments on their own schedule, without releasing the whole system.
- A failure elsewhere, such as in a reporting module, cannot take payments down with it.
- Other teams use a clear contract (the API and the `PaymentProcessed` event) instead of reading payment tables.

## Consequences

- Calls between services go over the network: slower, and they can fail. That is why I make [ADR 11: caching](0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md) and [ADR 12: resilience](0012-resilience-on-every-outgoing-call.md).
- No transaction can span two services. Other services see payments a moment later (eventual consistency), through events.
- More to run: its own pipeline, database, monitoring and on-call.
- For a small team or an early product, a modular monolith (one deployable app with strict internal modules) is often the better first step. If I keep the modules clean, I can split payments out later.

## Further reading

[Lesson 8: Architecture Styles: DDD, Clean Architecture and Microservices](https://www.immortalbrains.com/fullstack-architecture-styles).
