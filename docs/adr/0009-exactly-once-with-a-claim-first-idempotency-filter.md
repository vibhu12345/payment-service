# ADR 0009: Exactly once with a claim-first idempotency filter

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 9](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-9-exactly-once-with-a-claim-first-idempotency-filter)

## Context and decision

Clients retry when a call times out. An idempotency key (a unique ID the client sends with a request, and repeats on every retry) lets the server recognise the retry. Checking "already processed?" first is not enough: two requests can both check, both find nothing, and both do the work (a race condition). So I add a filter that claims the key in the database before the endpoint runs:

- It inserts a row into `IdempotencyKeys` with status "Processing", committed at once. Only one insert can succeed, on any server.
- The loser reads the row: still running gives 409 with `Retry-After`; already done replays the first response; a different request with the same key gives 422.
- Exceptions and 5xx responses release the key, so the client can retry. A claim times out after two minutes, so a crashed request does not block its key forever.
- A unique index on `Payments.RequestId` stays as the final guard.

| Step | Request A | Request B |
|---|---|---|
| 1 | Inserts the claim: succeeds | Inserts the claim: fails with a duplicate key |
| 2 | Runs the endpoint: limit, fee, payment and outbox row in one transaction | Reads the row: still "Processing", claim not expired |
| 3 | Stores the 201 response and marks the key "Completed" | Returns 409 Conflict with `Retry-After: 1`. It charges nothing |
| 4 | Returns 201 Created | The client retries after a second and gets A's 201 response replayed, with `Idempotent-Replayed: true` |

## Why

- It works across any number of servers and survives restarts, because the database is the single source of truth.
- It is one line per endpoint (`.WithIdempotency()`), so every endpoint that changes state gets the same, tested behaviour.
- Status codes follow the IETF Idempotency-Key draft, so clients know what each answer means.

## Consequences

- An extra database write and read on every request, and stored responses take space: a clean-up job must delete old keys.
- The filter stores the response just after the endpoint commits, so the resource still needs its own unique index for the small gap in between.
- Redis would be faster for the claim, but it is one more dependency, and it is not in the same database as the payment.
- Clients must send a key, and keep the same key across retries.

## Details

```csharp
// PaymentEndpoints.cs. The store behind the filter is registered by AddInfrastructure.
group.MapPost("/", CreatePaymentAsync)
    .RequireAuthorization(AuthPolicies.PaymentsWrite)
    .WithIdempotency();   // retries with the same Idempotency-Key get the first response
```

The heart of the filter, in the Api layer:

- [`src/Payments.Api/Idempotency/IdempotencyFilter.cs`](../../src/Payments.Api/Idempotency/IdempotencyFilter.cs)

The port in Application, and the claim in the Infrastructure store:

- [`src/Payments.Application/Idempotency/IIdempotencyStore.cs`](../../src/Payments.Application/Idempotency/IIdempotencyStore.cs)

## Further reading

[Lesson 5: Idempotency, Concurrency and Distributed Locks](https://www.immortalbrains.com/fullstack-idempotency-concurrency).
