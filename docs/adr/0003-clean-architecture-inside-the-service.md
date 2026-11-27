# ADR 0003: Clean architecture inside the service

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 3](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-3-clean-architecture-inside-the-service)

## Context and decision

I split the code into four projects, and dependencies only point inwards. The business rules in the middle know nothing about databases, HTTP or Azure.

```
src/
  Payments.Domain/          Payment, AccountType, IFeePolicy, PercentageFeePolicy, exceptions
  Payments.Application/     ProcessPaymentHandler, validator, request hasher, FeeCalculator,
                            interfaces: IPaymentRepository, IOutbox, IInbox, IUnitOfWork, ICustomerProfileProvider, IIdempotencyStore
  Payments.Infrastructure/  EF Core, outbox processor, Service Bus publisher, cache, Customer service client
  Payments.Api/             Program.cs and the inbound adapters (code that brings outside input into the app):
                            endpoints, error handling, authentication, idempotency filter,
                            Messaging/: the queue consumer and its message handler
tests/
  Payments.UnitTests/
  Payments.IntegrationTests/
infra/                      Terraform for Azure
.github/workflows/          ci, infra and deploy pipelines
```

An endpoint and a queue listener are both inbound adapters, so both live in `Payments.Api`. Infrastructure holds the outbound adapters: the code that calls out to a database, a broker or another service.

## Why

- I can test Domain and Application without a database, a web server or Azure.
- I can change Infrastructure (another database, another message broker) without touching a business rule.
- The compiler enforces the rule through project references, so it cannot erode quietly over time.

## Consequences

- More projects, interfaces and mapping than putting everything in one project.
- Simple features touch several layers. For a service with many small, independent features, vertical slices (one folder per feature, with its own handler and data access) can be simpler.
- Interfaces with only one implementation can feel like ceremony. They pay off in tests and when infrastructure changes.

## Details

Each project references only the layer inside it. The project files enforce the rule:

- [`src/Payments.Domain/Payments.Domain.csproj`](../../src/Payments.Domain/Payments.Domain.csproj)

Application defines the ports (interfaces) it needs; Infrastructure implements them:

- [`src/Payments.Application/Abstractions/IPaymentRepository.cs`](../../src/Payments.Application/Abstractions/IPaymentRepository.cs)

## Further reading

[Lesson 8: Architecture Styles: DDD, Clean Architecture and Microservices](https://www.immortalbrains.com/fullstack-architecture-styles).
