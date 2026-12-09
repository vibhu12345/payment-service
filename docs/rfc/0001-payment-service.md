# RFC 0001: Payment Service

- Status: Accepted
- Author: Deepak Mishra
- Date: 2026-11-27
- Explained in: [Lesson 0](https://www.immortalbrains.com/fullstack-sample-payment-service)

An RFC (request for comments) is the whole proposal. The team reviews it before the build starts. The [C4 diagrams](../architecture/c4.md), the [threat model](../architecture/threat-model.md) and the [ADRs](../adr/README.md) are part of it, kept in their own files.

## The problem

A business needs to take payments from its customers, and charge a fee on each one. Say I need to build a full enterprise payment processor for it. How would I go about it? I start with what it must do.

I write the plan as a design document (RFC, request for comments), so the team can review it before I build anything. Its parts are the sections of this lesson:

- The problem: why the work is needed
- Functional requirements: what the system must do
- What can fail and Non-functional requirements: how well it must do it
- C4 diagrams: the shape of the solution
- Threat model: how an attacker could abuse it
- ADRs (architecture decision records): one per decision, with why I chose it and what it costs

The FRs are one section of the RFC, not the RFC itself. The RFC is the whole proposal. An ADR records one decision the RFC leads to.

Where teams keep RFCs and ADRs varies:

- In a wiki such as Confluence, or a central architecture repository: easy for architects and other teams to find, search and comment on. This is common in larger companies, and for decisions that affect more than one service.
- In the service's own repository (a `docs/adr` folder): the decision is reviewed in the same pull request as the code, and it cannot drift from the code unnoticed. This suits decisions inside one service.
- Both: decisions across services in the central place, decisions inside one service in its repository, with links between them.

This sample is one service, so I keep its documents in the repository's `docs/` folder.

## Functional requirements

Functional requirements (FRs) say what the system does:

| FR | Requirement |
|---|---|
| FR1 | Accept a payment: request ID, customer, amount (and, in reality, a currency) |
| FR2 | Reject a payment above the customer's per-transaction limit |
| FR3 | Charge a fee by account type: 1% for Premium, 2% for Standard |
| FR4 | Record the payment |
| FR5 | Tell other systems a payment happened (ledger, notifications, analytics) |
| FR6 | Process each request only once, even if the client sends it again |
| FR7 | Return the result of the payment to the caller |

## A first solution

My first, straightforward solution meets all seven requirements:

```csharp
public class PaymentProcessor
{
    private static readonly Dictionary<string, decimal> CustomerLimits = new();
    private static readonly List<string> ProcessedRequests = new();

    public decimal Process(string requestId, string customerId, string accountType, decimal amount)   // FR1
    {
        if (ProcessedRequests.Contains(requestId))                                  // FR6
            return 0;

        ProcessedRequests.Add(requestId);

        if (!CustomerLimits.ContainsKey(customerId))
            CustomerLimits[customerId] = LoadCustomerLimit(customerId);

        if (amount > CustomerLimits[customerId])                                    // FR2
            throw new Exception("Limit exceeded");

        var fee = accountType == "PREMIUM" ? amount * 0.01m : amount * 0.02m;      // FR3

        SavePayment(requestId, customerId, amount, fee);                            // FR4
        PublishPaymentEvent(requestId, customerId, amount, fee);                    // FR5
        return fee;                                                                 // FR7
    }
    // LoadCustomerLimit, SavePayment and PublishPaymentEvent omitted
}
```

It works in a demo, on a laptop, with one user. The trouble starts in production.

## What can fail

When I run it on several servers, with real clients, networks and databases, these things happen:

| Scenario | What happens with the starting code | Breaks |
|---|---|---|
| The client times out and retries, and the retry reaches a different server | That server has its own `ProcessedRequests` list, so it charges the customer twice | FR6 |
| Two copies of the same request arrive at the same moment | Both pass `Contains` before either calls `Add` (a check-then-act race): charged twice | FR6 |
| The server restarts | The in-memory list starts empty again, so every retry charges again | FR6 |
| Many requests run at once on one server | `Dictionary` and `List` are not thread-safe: they can corrupt or throw | FR1, FR6 |
| The limit check throws, or `SavePayment` fails | The ID was already added, so a corrected retry returns 0 and the payment never happens | FR4, FR7 |
| A duplicate arrives | The caller gets 0, which looks like a real fee | FR7 |
| The process crashes after `SavePayment` but before `PublishPaymentEvent` | The payment exists, but no other system ever hears about it | FR5 |
| The event goes out, but the save rolls back | Other systems act on a payment that does not exist | FR5 |
| Finance raises a customer's limit | The cache keeps the old limit forever, until a restart | FR2 |
| A caller sends `accountType = "PREMIUM"` | They pay 1% instead of 2% | FR3 |
| The limit service is slow or down | Every payment waits or fails, with no timeout, retry or fallback | FR2 |
| The service has run for weeks | `ProcessedRequests` holds every ID ever seen; memory grows and `Contains` gets slower | FR6 |
| Something goes wrong in production | A generic `Exception`, no logs, no metrics: nobody can tell what or why | all |
| The business needs a new account type or fee rate | Edit the `if`, rebuild and redeploy | FR3 |

## Non-functional requirements

Non-functional requirements (NFRs) say how well the system must do its job. Each failure above points to one. These NFRs drive every decision in the rest of this lesson:

| NFR | What it means for this service | Addressed by |
|---|---|---|
| Idempotency and consistency | One payment per request ID, across servers, restarts and races; the payment and its event always agree | [ADR 9: idempotency filter](../adr/0009-exactly-once-with-a-claim-first-idempotency-filter.md); [ADR 10: SQL Server](../adr/0010-sql-server-with-ef-core.md); [ADR 13: outbox](../adr/0013-publish-events-through-a-transactional-outbox.md) |
| Correctness | Valid amounts only, fees by agreed rules and rounding, pricing never taken from the caller | [ADR 2: DDD](../adr/0002-domain-driven-design-for-the-payment-rules.md); [ADR 4: DI and fee strategy](../adr/0004-dependency-injection-options-and-a-fee-strategy.md); [ADR 8: Entra ID](../adr/0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md) |
| Security | Only allowed callers may pay; no secrets in code or configuration | [ADR 8: Entra ID](../adr/0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md); [ADR 16: Container Apps](../adr/0016-azure-container-apps-with-managed-identity.md) |
| Reliability and resilience | Keep working when a dependency is slow or down; never lose an event | [ADR 7: two entry points](../adr/0007-two-entry-points-and-webhooks-for-partners.md); [ADR 11: caching](../adr/0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md); [ADR 12: resilience](../adr/0012-resilience-on-every-outgoing-call.md); [ADR 13: outbox](../adr/0013-publish-events-through-a-transactional-outbox.md) |
| Performance and scalability | Handle growing load on more servers; do not block threads or call a dependency on every request | [ADR 1: microservice](../adr/0001-a-separate-payment-microservice.md); [ADR 5: async I/O](../adr/0005-async-i-o-and-an-injectable-clock.md); [ADR 7: two entry points](../adr/0007-two-entry-points-and-webhooks-for-partners.md); [ADR 11: caching](../adr/0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md) |
| Observability | See what each payment did, and alert someone when something goes wrong | [ADR 14: observability](../adr/0014-observability-from-day-one.md) |
| Maintainability and testability | Change rules and infrastructure safely; prove the hard cases, such as races, with tests | [ADR 2: DDD](../adr/0002-domain-driven-design-for-the-payment-rules.md); [ADR 3: clean architecture](../adr/0003-clean-architecture-inside-the-service.md); [ADR 4: DI and fee strategy](../adr/0004-dependency-injection-options-and-a-fee-strategy.md); [ADR 6: minimal APIs](../adr/0006-minimal-apis-with-problem-details.md); [ADR 15: tests](../adr/0015-unit-tests-plus-integration-tests-on-a-real-database.md) |
| Deployability | Every environment built from code; every change tested and released the same way | [ADR 16: Container Apps](../adr/0016-azure-container-apps-with-managed-identity.md); [ADR 17: Terraform and pipelines](../adr/0017-terraform-and-pipelines-for-every-change.md) |

In the rest of this lesson I meet these requirements one decision at a time. For each decision I say what I chose, why, and what it costs, and I show the code. The finished service is on [GitHub](https://github.com/vibhu12345/payment-service).

## Out of scope

| Lesson | Why not here |
|---|---|
| [Lesson 2: Memory Management and Garbage Collection](https://www.immortalbrains.com/fullstack-memory-gc) | No hot paths that need pooling or `Span<T>`; the service is I/O-bound |
| [Lesson 10: Integration and Migration](https://www.immortalbrains.com/fullstack-integration-migration) | A single new service: no legacy system to migrate or wrap |
| [Lesson 18: React Architecture](https://www.immortalbrains.com/fullstack-react-architecture); [Lesson 19: Web Performance, Accessibility and Front-End Security](https://www.immortalbrains.com/fullstack-web-performance-security) | The frontend sample comes next |
| [Lesson 20: AI Engineering](https://www.immortalbrains.com/fullstack-ai-engineering) | No AI features in the payment flow. For AI agents that apply this way of working to your own requirements, see [Use this design on your own requirements](https://www.immortalbrains.com/fullstack-sample-payment-service#use-this-design-on-your-own-requirements) |
