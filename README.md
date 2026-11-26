# Payment Service

[![ci](https://github.com/vibhu12345/payment-service/actions/workflows/ci.yml/badge.svg)](https://github.com/vibhu12345/payment-service/actions/workflows/ci.yml)

The sample project for the [FullStack Engineering Course](https://www.immortalbrains.com/fullstack-sample-payment-service) on immortalbrains.com. It brings the course's backend lessons together in one working service.

A .NET 10 microservice that processes payments **exactly once per request**. It started as a single `PaymentProcessor` class. This README explains what was wrong with that class, and how this service fixes each problem.

## What changed, and why

| Problem in the original class | What this service does |
|---|---|
| A static `Dictionary` and `List` are shared by every request, with no locking, so concurrent requests can corrupt them | No shared mutable state. Each request gets its own scoped services, and the state lives in SQL Server |
| `ProcessedRequests` grows forever (a memory leak), and `List.Contains` gets slower with every payment | Duplicates are found with a database lookup on a unique index, so the lookup stays fast and memory stays flat |
| Duplicates are only detected inside one process, so a second server or a restart processes the same payment again | A **unique index on `RequestId`** rejects the duplicate in the database, across every server and restart |
| Two requests with the same ID can both pass the `Contains` check (a check-then-act race) | If two requests race, the database accepts one insert and rejects the other. The loser returns the winner's result |
| The request is marked as processed **before** the work succeeds, so a failed payment can never be retried | The request is only recorded when the payment is saved. A rejected or failed request can be retried with the same key |
| A duplicate returns `0`, which looks like a valid fee | A duplicate returns the **stored result** with `200 OK`. The first call returns `201 Created` |
| The same key reused with a different amount is silently treated as a duplicate | The request body is hashed. Same key + different body returns `409 Conflict` |
| `SavePayment` and `PublishPaymentEvent` are separate writes (a dual write): a crash between them loses or invents an event | **Transactional outbox**: the payment and its event are saved in one transaction, and a background processor publishes the event to Azure Service Bus |
| Customer limits are cached forever, so a changed limit is never seen | `HybridCache` (in memory, plus Redis when configured) with a 5-minute expiry |
| The account type comes from the caller, so anyone can claim `"PREMIUM"` and pay a lower fee | The account type is read from the customer's profile, never from the request |
| Magic string `"PREMIUM"` and fee rates hard-coded in an if/else | An `AccountType` enum, and one fee policy per account type (the strategy pattern), with rates in configuration |
| No rounding rule for fees | Fees are rounded to two decimals with an explicit rounding mode |
| `throw new Exception("Limit exceeded")` | Typed exceptions, mapped to Problem Details responses: 400, 409, 422 |
| No input validation | The request is checked before any work: key, customer, amount (positive, at most two decimals) and currency |
| Synchronous code, no cancellation, not testable | Async I/O with `CancellationToken` everywhere, and every dependency injected through an interface |
| No logging, metrics, tracing, health checks or security | Structured logs, OpenTelemetry traces and metrics, liveness and readiness checks, JWT authentication with scopes |

## Architecture

Clean architecture: dependencies point inwards, and the domain depends on nothing.

```
Payments.Api            HTTP endpoints, auth, Problem Details, OpenTelemetry, health checks
   │
Payments.Infrastructure EF Core + SQL Server, outbox processor, Service Bus, HybridCache, Customer service client
   │
Payments.Application    ProcessPaymentHandler, validation, fee calculator, interfaces (ports)
   │
Payments.Domain         Payment entity, AccountType, fee policies, business exceptions
```

### Request flow: `POST /payments`

```
Client ──POST /payments (Idempotency-Key: abc)──► API
  1. Validate the request                                   → 400 if invalid
  2. Payment with RequestId "abc" already in the database?
       yes, same body      → 200 with the stored result
       yes, different body → 409
  3. Load the customer profile (cache → Customer service)   → 422 if unknown
  4. Amount over the customer's limit?                      → 422
  5. Fee = policy for the customer's account type
  6. One transaction: INSERT Payment + INSERT OutboxMessage
       unique index violation (a parallel request won) → 200 with the winner's result
  7. → 201 Created

OutboxProcessor (background, every 2 s)
  claim a batch of unpublished messages (UPDLOCK, READPAST) → send to Service Bus → mark as published
```

### Why each choice

- **Idempotency in the database, not in memory.** It survives restarts and works across any number of servers. The unique index is the final guard against races.
- **Outbox instead of publishing directly.** Saving and publishing can't be one transaction across SQL Server and Service Bus. The outbox makes them one transaction in SQL Server, and publishes afterwards. Delivery is at least once, so every message has a stable `MessageId` that consumers use to drop repeats.
- **Outbox processor with `UPDLOCK, READPAST`.** Several instances can run at once without publishing the same message twice in parallel.
- **Typed `HttpClient` with the standard resilience handler** for the Customer service: timeouts, retries with backoff, and a circuit breaker.
- **`TimeProvider` instead of `DateTime.UtcNow`**, so tests control time.

## Infrastructure and pipelines

- `infra/`: Terraform for Azure: Container Apps, Azure SQL (Entra ID only), Service Bus with duplicate detection, a container registry and a managed identity. See [infra/README.md](infra/README.md).
- `.github/workflows/ci.yml`: build, unit tests and integration tests on every pull request.
- `.github/workflows/infra.yml`: `terraform plan` on pull requests; apply the saved plan after merge.
- `.github/workflows/deploy.yml`: build the image once, tag it with the commit SHA, push it, roll it out and smoke-test `/health/ready`.

The workflows sign in to Azure with OIDC (workload identity federation), so no Azure secret is stored in GitHub. They read these repository variables: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `ACR_NAME`, `ACR_LOGIN_SERVER`, `CONTAINER_APP_NAME`, `RESOURCE_GROUP`.

## Project layout

```
src/
  Payments.Domain/          Payment, AccountType, IFeePolicy, PercentageFeePolicy, exceptions
  Payments.Application/     ProcessPaymentHandler, GetPaymentHandler, validator, request hasher,
                            FeeCalculator, PaymentsMetrics, interfaces
  Payments.Infrastructure/  PaymentsDbContext, repository, outbox, unit of work, OutboxProcessor,
                            Service Bus publisher, customer profile sources and cache
  Payments.Api/             Program.cs, endpoints, exception handler, auth policies
tests/
  Payments.UnitTests/         Domain and handler tests with in-memory fakes (no database)
  Payments.IntegrationTests/  Real API + real SQL Server in Docker (Testcontainers)
infra/                        Terraform for Azure
.github/workflows/            CI, infrastructure and deployment pipelines
```

## Run it locally

Requirements: the .NET 10 SDK and Docker.

**Option 1: everything in Docker**

```bash
docker compose up --build
```

The API listens on http://localhost:5080. Open `src/Payments.Api/Payments.Api.http` in Visual Studio, Rider or VS Code (REST Client) and send the sample requests.

**Option 2: API from your IDE, database in Docker**

```bash
docker compose up sql redis -d
dotnet run --project src/Payments.Api
```

In Development:
- the database is created automatically (`Database:EnsureCreated`);
- every request is signed in as a local developer (`Auth:UseDevelopmentAuth`), so no token is needed;
- two test customers come from `appsettings.Development.json`: `C-1001` (Premium, limit 100,000) and `C-2001` (Standard, limit 25,000);
- events are written to the log, because no Service Bus is configured.

Example:

```bash
curl -i -X POST http://localhost:5080/payments \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: 7f1c2a9e-0d4b-4a51-9d1e-3b6f0c8a1234" \
  -d '{"customerId":"C-1001","amount":1500.00,"currency":"INR"}'
```

Run it twice: the first call returns `201`, the second `200` with the same body.

## Run the tests

```bash
dotnet test tests/Payments.UnitTests
dotnet test tests/Payments.IntegrationTests   # needs Docker running
```

The integration tests include a concurrency test: 10 parallel requests with the same key must create exactly one payment.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings:Payments` | SQL Server or Azure SQL |
| `ConnectionStrings:Redis` | Optional. Adds Redis as the shared cache level |
| `Auth:Authority`, `Auth:Audience` | Your Entra ID tenant and the API's app ID URI |
| `Fees:Rates:Standard`, `Fees:Rates:Premium` | Fee rate per account type (0.02 = 2%). Checked at startup |
| `CustomerService:BaseUrl` | The Customer service. When empty, customers come from `LocalCustomers` |
| `ServiceBus:FullyQualifiedNamespace` | In Azure: uses managed identity, no secret |
| `ServiceBus:ConnectionString` | Locally, or for the Service Bus emulator |
| `ServiceBus:TopicName` | Topic for `PaymentProcessed` events (default `payments`) |
| `Outbox:*` | Poll interval, batch size, lock duration, maximum attempts |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Environment variable: where to send traces and metrics |

Callers need the `Payments.Write` scope (users) or app role (services) to create payments, and `Payments.Read` to read them.

## Before production

- **Migrations.** `EnsureCreated` is for local runs and tests only. Create migrations and apply them from the pipeline:
  ```bash
  dotnet tool install --global dotnet-ef
  dotnet ef migrations add InitialCreate -p src/Payments.Infrastructure -s src/Payments.Api
  dotnet ef migrations bundle -p src/Payments.Infrastructure -s src/Payments.Api -o efbundle
  ```
- **Service Bus.** Turn on duplicate detection on the topic, so a message re-sent by the outbox (same `MessageId`) is dropped.
- **Identity.** Run with a managed identity: an Azure SQL login for the database, and the `Azure Service Bus Data Sender` role on the namespace. Keep any remaining secrets in Key Vault.
- **Customer ownership.** Check that the caller may pay for the `customerId` in the request, for example by comparing it with a claim in the token. How you do this depends on your identity model.

## Possible next steps

- **Daily or monthly limits.** Today the limit is per transaction. A cumulative limit needs a usage row per customer and day, updated in the same transaction with optimistic concurrency (a row version), so two parallel payments can't both pass.
- **Rate limiting** per customer or client (`Microsoft.AspNetCore.RateLimiting`).
- **Clean-up job** to delete published outbox rows after a few days.
- **Consumer side.** Services that handle `PaymentProcessed` should keep an inbox table of processed message IDs.

## Notes

- Package versions are in `Directory.Packages.props`. Run `dotnet list package --outdated` and update them if needed.
- Nullable warnings fail the build, because in payment code they are real bugs.
