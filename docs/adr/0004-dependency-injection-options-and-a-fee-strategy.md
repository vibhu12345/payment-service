# ADR 0004: Dependency injection, options and a fee strategy

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 4](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-4-dependency-injection-options-and-a-fee-strategy)

## Context and decision

Classes ask for what they need in their constructor; the DI container (the part of .NET that creates objects and their dependencies) supplies it. Fees use the strategy pattern: one `IFeePolicy` per account type, with rates from configuration.

## Why

- I can test each class with fakes, because no class creates its own dependencies.
- I set lifetimes explicitly: handlers are scoped (one per request); so is the profile provider, because it uses a typed `HttpClient`.
- A new account type means a new policy and a new configuration line, not an edited `if` (the open/closed principle). Finance can change rates without a code change.
- `ValidateOnStart` stops the app at startup if a rate is missing, instead of failing the first payment.

## Consequences

- Indirection: to follow a call, you look at the registration as well as the class.
- With only two account types, an `if` would be shorter. The strategy earns its place once rates change often or the business adds types.
- A wrong lifetime (for example, a scoped service captured in a singleton) is a classic bug that the container only partly detects.

## Details

Each layer registers its own services, and `Program.cs` calls them:

- [`src/Payments.Api/Program.cs`](../../src/Payments.Api/Program.cs)

The strategy pattern: one fee policy per account type, chosen by the calculator:

- [`src/Payments.Domain/Fees/IFeePolicy.cs`](../../src/Payments.Domain/Fees/IFeePolicy.cs)

- [`src/Payments.Api/appsettings.json`](../../src/Payments.Api/appsettings.json)

## Further reading

[Lesson 3: SOLID, Design Principles and Dependency Injection](https://www.immortalbrains.com/fullstack-solid-di).
