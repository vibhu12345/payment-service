# ADR 0006: Minimal APIs with Problem Details

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 6](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-6-minimal-apis-with-problem-details)

## Context and decision

I write the endpoints as minimal APIs (routes mapped straight to methods, without controllers) that return typed results. I turn every error into a Problem Details response (a standard JSON error format, RFC 9457), with a trace ID and never a stack trace.

## Why

- Less code and faster startup than controllers, and typed results describe every possible response for OpenAPI.
- Callers get one error format for everything, with a status code that says what to do: fix the request (400), retry later (409), or stop (422).
- One exception handler maps business exceptions to responses, so handlers stay free of HTTP code.

## Consequences

- Large APIs need discipline to stay organised: route groups and one endpoints file per area.
- Some controller features (filters by attribute, conventions) work differently, so teams used to MVC need to adjust.

## Details

| Situation | Status | Body |
|---|---|---|
| New payment | 201 Created | The payment, with a `Location` header |
| Same key, same body, already done | 201 Created (replayed) | The first response, byte for byte, with an `Idempotent-Replayed: true` header |
| Same key, still being processed | 409 Conflict | Problem Details, with a `Retry-After: 1` header |
| Missing key, or an invalid body | 400 Bad Request | Validation Problem Details, with errors per field |
| Same key, different body | 422 Unprocessable Entity | Problem Details |
| Over the limit, or unknown customer | 422 Unprocessable Entity | Problem Details, with the limit |
| No or invalid token | 401 Unauthorized | Empty |
| Token without the `Payments.Write` scope or role | 403 Forbidden | Empty |
| Anything unexpected | 500 | Problem Details with a trace ID, never a stack trace |

- [`src/Payments.Api/Endpoints/PaymentEndpoints.cs`](../../src/Payments.Api/Endpoints/PaymentEndpoints.cs)

One exception handler turns business errors into Problem Details:

- [`src/Payments.Api/ErrorHandling/ApiExceptionHandler.cs`](../../src/Payments.Api/ErrorHandling/ApiExceptionHandler.cs)

## Further reading

[Lesson 4: Building Web APIs with ASP.NET Core](https://www.immortalbrains.com/fullstack-aspnetcore-apis).
