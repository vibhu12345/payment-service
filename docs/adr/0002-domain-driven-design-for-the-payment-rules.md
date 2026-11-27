# ADR 0002: Domain-driven design for the payment rules

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 2](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-2-domain-driven-design-for-the-payment-rules)

## Context and decision

The business rules (limits, fees, money, "exactly once") are the reason the service exists, so I model them first, in the language the business uses (DDD's ubiquitous language). I make `Payment` an aggregate root (the one object that guards its own consistency): nothing can create it in an invalid state.

## Why

- Rules live in one place. A payment with a negative amount, three decimals or a fee above the amount cannot exist anywhere in the code.
- Code and conversations use the same words: payment, fee policy, per-transaction limit, account type. New developers and finance read the same model.
- I can test the rules alone, in milliseconds, with no database.

## Consequences

- More classes and more ceremony than a simple CRUD (create, read, update, delete) service. For screens that only edit data, it is overkill.
- EF Core needs some help to save rich objects: private setters and a private constructor.
- The model needs real conversations with the business to be right. Here I keep it light: one aggregate, value-like rules, domain exceptions.

## Details

A rich domain entity guards its own rules. Nothing outside can create an invalid payment:

- [`src/Payments.Domain/Payments/Payment.cs`](../../src/Payments.Domain/Payments/Payment.cs)

## Further reading

[Lesson 8: Architecture Styles: DDD, Clean Architecture and Microservices](https://www.immortalbrains.com/fullstack-architecture-styles).
