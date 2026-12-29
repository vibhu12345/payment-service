# Payment Service

[![ci](https://github.com/vibhu12345/payment-service/actions/workflows/ci.yml/badge.svg)](https://github.com/vibhu12345/payment-service/actions/workflows/ci.yml)

The sample project for the [free .NET Architect Course](https://www.immortalbrains.com/courses/dotnetarchitect) on immortalbrains.com. It brings the course's backend lessons together in one working service. [Lesson 0](https://www.immortalbrains.com/fullstack-sample-payment-service) walks through the design, one decision at a time.

A .NET 10 microservice that processes payments **exactly once per request**. It started as a single `PaymentProcessor` class. This README explains what was wrong with that class, and how this service fixes each problem.

The design is written down in [`docs/`](docs/README.md): the [RFC](docs/rfc/0001-payment-service.md), [C4 diagrams](docs/architecture/c4.md), [threat model](docs/architecture/threat-model.md) and [17 ADRs](docs/adr/README.md).

## What changed, and why

| Problem in the original class | What this service does |
|---|---|
| A static `Dictionary` and `List` are shared by every request, with no locking, so concurrent requests can corrupt them | No shared mutable state. Each request gets its own scoped services, and the state lives in SQL Server |
| `ProcessedRequests` grows forever (a memory leak), and `List.Contains` gets slower with every payment | Duplicates are found with a database lookup on a unique index, so the lookup stays fast and memory stays flat |
| Duplicates are only detected inside one process, so a second server or a restart processes the same payment again | A **unique index on `RequestId`** rejects the duplicate in the database, across every server and restart |
| Two requests with the same ID can both pass the `Contains` check (a check-then-act race) | An **idempotency endpoint filter** claims the key first: an `IdempotencyKeys` row is inserted before the endpoint runs. A parallel request finds the claim and gets `409 Conflict` with `Retry-After`; its retry gets the stored response |
| The request is marked as processed **before** the work succeeds, so a failed payment can never be retried | The key is marked "completed", with the response, only after the endpoint succeeds. A rejected or failed request releases its claim, so it can be retried with the same key |
| A duplicate returns `0`, which looks like a valid fee | A retry gets the **first response replayed**: the same status (`201`), `Location` and body, plus an `Idempotent-Replayed: true` header |
| The same key reused with a different amount is silently treated as a duplicate | The request body is hashed. Same key + different body returns `422 Unprocessable Entity` |
| `SavePayment` and `PublishPaymentEvent` are separate writes (a dual write): a crash between them loses or invents an event | **Transactional outbox**: the payment and its event are saved in one transaction, and a background processor publishes the event to Azure Service Bus |
| Customer limits are cached forever, so a changed limit is never seen | `HybridCache` backed by FusionCache (in memory, plus Redis and a backplane when configured), with a 5-minute expiry, and fail-safe if the Customer service is down |
| The account type comes from the caller, so anyone can claim `"PREMIUM"` and pay a lower fee | The account type is read from the customer's profile, never from the request |
| Magic string `"PREMIUM"` and fee rates hard-coded in an if/else | An `AccountType` enum, and one fee policy per account type (the strategy pattern), with rates in configuration |
| No rounding rule for fees | Fees are rounded to two decimals with an explicit rounding mode |
| `throw new Exception("Limit exceeded")` | Typed exceptions, mapped to Problem Details responses: 400, 409, 422 |
| No input validation | The request is checked before any work: key, customer, amount (positive, at most two decimals) and currency |
| Synchronous code, no cancellation, not testable | Async I/O with `CancellationToken` everywhere, and every dependency injected through an interface |
| No logging, metrics, tracing, health checks or security | Structured logs, OpenTelemetry traces and metrics, liveness and readiness checks, JWT authentication with scopes |

## Learn the ideas behind the code

Each part of this service has a lesson that explains how it works and when to use it. The lessons are free to read, with no sign-up.

| In this repository | Lesson |
|---|---|
| Idempotency filter, unique index, parallel requests | [Lesson 5: Idempotency, Concurrency and Distributed Locks](https://www.immortalbrains.com/fullstack-idempotency-concurrency) |
| Transactional outbox, inbox, command queue, webhooks | [Lesson 9: Event-Driven Design](https://www.immortalbrains.com/fullstack-event-driven) |
| Layers, domain model, dependencies that point inwards | [Lesson 8: Architecture Styles](https://www.immortalbrains.com/fullstack-architecture-styles) |
| Dependency injection, options, fee strategy | [Lesson 3: SOLID and Dependency Injection](https://www.immortalbrains.com/fullstack-solid-di) |
| Minimal APIs, endpoint filters, Problem Details | [Lesson 4: Building Web APIs with ASP.NET Core](https://www.immortalbrains.com/fullstack-aspnetcore-apis) |
| Customer profile cache with FusionCache and Redis | [Lesson 6: Caching in .NET](https://www.immortalbrains.com/fullstack-caching) |
| Timeouts, retries and circuit breaker for the Customer service | [Lesson 7: Resilience](https://www.immortalbrains.com/fullstack-resilience) |
| JWT authentication, scopes, threat model | [Lesson 12: Identity and Security](https://www.immortalbrains.com/fullstack-identity-security) |
| Terraform, Docker and the GitHub Actions workflows | [Lesson 15: DevOps](https://www.immortalbrains.com/fullstack-devops) |
| Integration tests with Testcontainers | [Lesson 17: Testing](https://www.immortalbrains.com/fullstack-testing) |

See [all 21 lessons](https://www.immortalbrains.com/courses/dotnetarchitect), from async and memory to Azure, React and AI engineering.

## Architecture

Clean architecture: dependencies point inwards, and the domain depends on nothing.

```
Payments.Api            HTTP endpoints, auth, Problem Details, OpenTelemetry, health checks
   │
Payments.Infrastructure EF Core + SQL Server, outbox processor, Service Bus, FusionCache (behind HybridCache), Customer service client
   │
Payments.Application    ProcessPaymentHandler, validation, fee calculator, interfaces (ports)
   │
Payments.Domain         Payment entity, AccountType, fee policies, business exceptions
```

### Request flow: `POST /payments`

```
Client ──POST /payments (Idempotency-Key: abc)──► API

Idempotency filter (Payments.Api/Idempotency, added with .WithIdempotency())
  1. No Idempotency-Key header                              → 400
  2. Claim "POST /payments/|<caller>" + "abc": INSERT IdempotencyKeys (Processing), committed at once
       still processing              → 409 + Retry-After: 1
       completed, same request       → replay the stored response (201, same body, Idempotent-Replayed: true)
       different request             → 422
       processing past its timeout (the earlier request crashed) → take it over
  3. Run the endpoint, capture its response
  4. Status < 500 → store the response, mark completed.  Exception or 5xx → release the key

ProcessPaymentHandler
  5. Validate the request                                   → 400 if invalid
  6. Load the customer profile (cache → Customer service)   → 422 if unknown
  7. Amount over the customer's limit?                      → 422
  8. Fee = policy for the customer's account type
  9. One transaction: INSERT Payment + INSERT OutboxMessage → 201 Created
  Final guard: a unique index on Payments.RequestId. If it ever fires, the stored payment is returned.

OutboxProcessor (background, every 2 s)
  claim a batch of unpublished messages (UPDLOCK, READPAST) → send to Service Bus → mark as published
```

### Why each choice

- **Idempotency as an endpoint filter, split across the layers.** Any endpoint in this service opts in with `.WithIdempotency()`. The filter is HTTP, so it lives in Api; it uses the `IIdempotencyStore` port from Application; the EF Core store and the `IdempotencyKeys` table live in Infrastructure. The filter knows nothing about payments. The filter claims the key in the database before the endpoint runs, so a parallel request on any server gets 409 instead of a second execution. Keys are scoped by endpoint and caller, so two clients that pick the same key never collide. A claim has a timeout (`Idempotency:ProcessingTimeout`, 2 minutes), so a crashed request does not block its key forever.
- **A unique index on each resource as the final guard.** The filter stores the response just after the endpoint's own transaction commits. If the process dies in that gap, the claim expires and a retry runs the endpoint again; the unique index on `Payments.RequestId` then stops a second payment, and the handler returns the first one.
- **Status codes follow the IETF Idempotency-Key draft:** 409 for a request still in progress, 422 for a key reused with a different body.
- **Outbox instead of publishing directly.** Saving and publishing can't be one transaction across SQL Server and Service Bus. The outbox makes them one transaction in SQL Server, and publishes afterwards. Delivery is at least once, so every message has a stable `MessageId` that consumers use to drop repeats.
- **Outbox processor with `UPDLOCK, READPAST`.** Several instances can run at once without publishing the same message twice in parallel.
- **Typed `HttpClient` with the standard resilience handler** for the Customer service: timeouts, retries with backoff, and a circuit breaker.
- **`TimeProvider` instead of `DateTime.UtcNow`**, so tests control time.

## Two entry points: HTTP and a command queue

The same `ProcessPaymentHandler` runs behind both:

| | HTTP API (`POST /payments`) | Command queue (`payment-commands`) |
|---|---|---|
| For | Callers who wait for the answer, such as a checkout screen | Callers who don't: batch jobs, saga orchestrators, bursty producers |
| Request ID | The `Idempotency-Key` header | The Service Bus `MessageId` |
| Duplicates | The idempotency filter (claim first, replay the response); the unique index as the final guard | An inbox row for the `MessageId`, saved in the same transaction as the work; Service Bus duplicate detection; the unique index as the final guard |
| Success | `201 Created` with the payment | A `PaymentProcessed` event on the `payments` topic |
| Business rejection | `400` or `422` Problem Details | A `PaymentRejected` event on the `payments` topic, with a reason |
| Unexpected error | `500`; the client retries with the same key | The message is abandoned and retried; after 10 deliveries it moves to the dead-letter queue |

Send a command:

```csharp
await sender.SendMessageAsync(new ServiceBusMessage(BinaryData.FromObjectAsJson(
    new { customerId = "C-1001", amount = 1500.00m, currency = "INR" }))
{
    MessageId = requestId,   // the request ID: reuse it on every retry
    ContentType = "application/json"
});
```

Turn the queue on with `PaymentCommands:Enabled = true` (it needs Service Bus). Commands go to a **queue**, not a topic: a topic is for events that many subscribers may read, while a command must be handled exactly once.

The queue handler uses an **inbox** (`InboxMessages`: one row per message it has handled), not the HTTP claim-first store. The inbox row is added to the same `SaveChanges` as the payment or the `PaymentRejected` event, so the work and the "handled" record commit together, or not at all:

| | Claim first (HTTP) | Inbox (queue) |
|---|---|---|
| Transactions | Three: claim, work, done | One: the work and the inbox row together |
| A crash between the work and "done" | A redelivery can publish a second rejection | Cannot happen |
| Two copies at once | The second gets 409 | Both run; the second rolls back on the inbox key `(Consumer, MessageId)` |
| Why this path uses it | A retry needs a 409 or the stored response | Nobody waits for a response |

A redelivered message, processed or rejected, is skipped and publishes nothing twice. A `MessageId` reused for a different command is dead-lettered with the reason `MessageIdReused`, with no event: a `PaymentRejected` with that ID would tell subscribers that the original payment failed. Old inbox rows can be deleted once they are older than the redelivery window (the `HandledAt` index is there for that job).

The queue adapter lives in `Payments.Api/Messaging`, next to the endpoints, not in Infrastructure. A queue listener is an inbound adapter (code that brings outside input into the app), just like an endpoint. Stopping duplicates and turning errors into a reply are edge jobs, so each entry point does them its own way:

| Job | HTTP | Queue |
|---|---|---|
| Receive | Endpoint | `PaymentCommandConsumer` |
| Idempotency | `IdempotencyFilter`: claim first | `ProcessPaymentMessageHandler`: inbox row with the work |
| Errors become a reply | `ApiExceptionHandler`: Problem Details | `ProcessPaymentMessageHandler`: a `PaymentRejected` event |
| Business logic | `ProcessPaymentHandler` (Application) | `ProcessPaymentHandler` (Application) |

Both run in the same container. If the queue load ever needs to scale apart from the HTTP load, move `Messaging/` into its own worker project and scale it on queue length.

## Webhooks for external partners

Partners that can't join our Service Bus get results by webhook. They **register an endpoint in advance**; a payment request never carries a callback URL.

```
payments topic ──► "webhooks" subscription ──► WebhookFanOutConsumer ──► WebhookDeliveries table
                                                 (one row per partner that wants the event type)
WebhookDeliveryProcessor (background) ──► signed POST to the partner ──► 2xx: Succeeded
                                                                        else: retry later, then Failed
```

| Why a dispatcher instead of a callback URL per request | |
|---|---|
| No SSRF from request data | URLs are checked once, at registration (https only, no private or internal addresses), and every address is checked again just before connecting. Redirects are not followed |
| Partners can trust the call | Every request is signed as in the [Standard Webhooks](https://www.standardwebhooks.com) spec: `webhook-id`, `webhook-timestamp` and `webhook-signature` (HMAC-SHA256) headers |
| Nothing is lost while a partner is down | Deliveries are stored and retried with growing delays (5 s, 5 min, 30 min, 2 h, 5 h, 10 h, 10 h); after the last attempt they are marked `Failed` and can be replayed |
| Duplicates are harmless | Each event is queued once per subscription (unique index), and `webhook-id` stays the same on every retry, so receivers can drop repeats |
| It reuses what already exists | It is one more consumer of the events on the payments topic; payment code knows nothing about webhooks |

Manage subscriptions (needs the `Webhooks.Manage` scope or role):

| Endpoint | Does |
|---|---|
| `POST /webhooks/subscriptions` | Register `{ name, url, eventTypes }`. Returns the signing secret **once** |
| `GET /webhooks/subscriptions` | List subscriptions (without secrets) |
| `DELETE /webhooks/subscriptions/{id}` | Deactivate |
| `GET /webhooks/subscriptions/{id}/deliveries?status=Failed` | See recent deliveries and errors |
| `POST /webhooks/deliveries/{id}/replay` | Send a delivery again |

Turn it on with `Webhooks:Enabled = true`. Without Service Bus (local runs), events go to the fan-out directly, so you can try webhooks with a local receiver by also setting `AllowHttp` and `AllowPrivateNetworks` (never in production).

## Infrastructure and pipelines

- `infra/`: Terraform for Azure: Container Apps, Azure SQL (Entra ID only), Service Bus with duplicate detection, a container registry and a managed identity. See [infra/README.md](infra/README.md).
- `.github/workflows/ci.yml`: builds the solution and runs the unit and integration tests on every pull request and every push to `main`. It needs no Azure account.
- `.github/workflows/infra.yml`: runs `terraform plan` and, if you select "Apply", applies that saved plan.
- `.github/workflows/deploy.yml`: puts one image per commit into the registry, tags it with the commit SHA, rolls it out and smoke-tests `/health/ready`. The production run copies the image from the dev registry, so production gets the same image that ran in dev.

`infra` and `deploy` need an Azure subscription, so they run only when you start them by hand (Actions tab, "Run workflow"). In a team with a subscription, also run the plan on every pull request that changes `infra/`.

Both sign in to Azure with OIDC (workload identity federation), so no Azure secret is stored in GitHub. Create two GitHub environments, `dev` and `prod`, add required reviewers to `prod`, and set these variables in each one:

| Variable | Used by |
|---|---|
| `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | `infra` and `deploy` |
| `ACR_NAME`, `ACR_LOGIN_SERVER`, `CONTAINER_APP_NAME`, `RESOURCE_GROUP` | `deploy`. Take the values from the Terraform outputs |
| `SOURCE_ACR_LOGIN_SERVER` | `deploy`, in `prod` only: the login server of the dev registry |

## Project layout

```
src/
  Payments.Domain/          Payment, AccountType, IFeePolicy, PercentageFeePolicy, exceptions
  Payments.Application/     ProcessPaymentHandler, GetPaymentHandler, validator, request hasher, IIdempotencyStore, IInbox,
                            FeeCalculator, PaymentsMetrics, interfaces
  Payments.Infrastructure/  PaymentsDbContext, repository, idempotency store and table, inbox, outbox, unit of work, OutboxProcessor,
                            Service Bus publisher, customer profile sources and cache
  Payments.Api/             Program.cs, endpoints, exception handler, auth policies,
                            Idempotency/: the endpoint filter and .WithIdempotency()
                            Messaging/: the queue adapter (PaymentCommandConsumer, ProcessPaymentMessageHandler)
tests/
  Payments.UnitTests/         Domain and handler tests with in-memory fakes (no database)
  Payments.IntegrationTests/  Real API + real SQL Server in Docker (Testcontainers)
infra/                        Terraform for Azure
.github/workflows/            CI, infrastructure and deployment pipelines
docs/                         RFC, C4 diagrams, threat model and ADRs
.claude/agents/               Developer and reviewer agents for Claude Code
.github/agents/               The same agents for GitHub Copilot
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

Run it twice: both calls return `201` with the same body, and the second has `Idempotent-Replayed: true`. Change the amount but keep the key, and you get `422`.

## Run the tests

```bash
dotnet test --project tests/Payments.UnitTests
dotnet test --project tests/Payments.IntegrationTests   # needs Docker running
```

The integration tests include a concurrency test: 10 parallel requests with the same key must create exactly one payment; the others get 409 or the replayed 201.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings:Payments` | SQL Server or Azure SQL |
| `ConnectionStrings:Redis` | Optional. Adds Redis as the shared cache level, and the backplane that keeps each instance's in-memory copy in sync |
| `Auth:Authority`, `Auth:Audience` | Your Entra ID tenant and the API's client ID |
| `Fees:Rates:Standard`, `Fees:Rates:Premium` | Fee rate per account type (0.02 = 2%). Checked at startup |
| `CustomerService:BaseUrl` | The Customer service. When empty, customers come from `LocalCustomers` |
| `ServiceBus:FullyQualifiedNamespace` | In Azure: uses managed identity, no secret |
| `ServiceBus:ConnectionString` | Locally, or for the Service Bus emulator |
| `ServiceBus:TopicName` | Topic for `PaymentProcessed` events (default `payments`) |
| `Idempotency:ProcessingTimeout` | How long a claim stays valid before it counts as crashed (default 2 minutes) |
| `Idempotency:HeaderName`, `MaxKeyLength`, `RetryAfterSeconds` | Header name (default `Idempotency-Key`), maximum key length, and the `Retry-After` value for 409 |
| `Webhooks:Enabled`, `MaxAttempts`, `Timeout`, `TopicSubscription` | Webhook delivery (off by default). `AllowHttp` and `AllowPrivateNetworks` are for local testing only |
| `PaymentCommands:Enabled`, `QueueName`, `MaxConcurrentCalls` | The queue entry point (off by default; needs Service Bus) |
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

## Using the idempotency filter on more endpoints

```csharp
// The store and options are registered by AddInfrastructure. Then, on any endpoint that changes state:
app.MapPost("/refunds", CreateRefundAsync).WithIdempotency();
app.MapPost("/transfers", CreateTransferAsync).WithIdempotency(o => o.Scope = "transfers");
// Key optional: lets the caller skip the idempotency check by not sending the header
app.MapPut("/profiles/{id}", UpdateProfileAsync).WithIdempotency(o => o.RequireKey = false);
```

| Piece | Layer | Why |
|---|---|---|
| `IdempotencyFilter`, `.WithIdempotency()`, `StoredResponseResult` | `Payments.Api/Idempotency` | HTTP: headers, status codes, replayed responses |
| `IIdempotencyStore`, `IdempotencyOptions` | `Payments.Application/Idempotency` | A port, like `IPaymentRepository`: Api uses it, Infrastructure implements it |
| `EfIdempotencyStore`, `IdempotencyKey` and its mapping | `Payments.Infrastructure` | Persistence, in the same database as the payments |

The request hash covers the endpoint's bound arguments (route values, query, body), not services, the cancellation token or the key header itself. The filter stores and replays responses under 500; exceptions and 5xx responses release the key, so the client can retry.

To share the filter with other services later, move these pieces into two packages: one for the filter (ASP.NET Core) and one for the EF Core store.

## AI agents: build and review with this design

The repository ships two agents, for both Claude Code and GitHub Copilot. Both tools get the same instructions.

| Agent | What it does | Claude Code | GitHub Copilot |
|---|---|---|---|
| `dotnet-azure-developer` | Turns plain requirements in any domain into an RFC, C4 diagrams, a threat model and ADRs, then layered code, tests and infrastructure | `.claude/agents/dotnet-azure-developer.md` | `.github/agents/dotnet-azure-developer.agent.md` |
| `dotnet-azure-reviewer` | Checks the change against the RFC, the ADRs and an enterprise checklist; runs the build and tests; reports findings without editing | `.claude/agents/dotnet-azure-reviewer.md` | `.github/agents/dotnet-azure-reviewer.agent.md` |

**Claude Code:** ask, for example, "Use the dotnet-azure-developer agent to add refunds: a customer can refund a payment within 30 days", then "Use the dotnet-azure-reviewer agent to review the change". Run `/agents` to see them.

**GitHub Copilot (VS Code):** pick the agent from the agents list in Copilot Chat. When the developer finishes, select **Review the changes** to hand over to the reviewer; the reviewer offers **Fix the findings** to hand back.

**Any repository, any domain.** The agent files are generic: nothing in them is about payments or this repository. Each agent first reads the repository it is in (README, `docs/`, the solution layout, an existing feature) and follows its conventions. Where the repository has none, it uses the .NET and Azure defaults written in the agent file. To use them elsewhere, copy `.claude/agents/` and `.github/agents/`. Copying [`docs/templates/`](docs/templates/) too gives them a starting RFC, ADR and review format.

In this repository, the agents also find [`docs/playbook/recipes.md`](docs/playbook/recipes.md), which lists the files to copy for common changes here.

The reviewer has a separate context, and no edit tools in Claude Code, so it checks the work instead of defending it. Both files use `model: inherit` in Claude Code, so they run on whichever model you choose.

## Possible next steps

- **Daily or monthly limits.** Today the limit is per transaction. A cumulative limit needs a usage row per customer and day, updated in the same transaction with optimistic concurrency (a row version), so two parallel payments can't both pass.
- **Rate limiting** per customer or client (`Microsoft.AspNetCore.RateLimiting`).
- **Clean-up job** to delete published outbox rows and completed idempotency keys after a few days.
- **Consumer side.** Services that handle `PaymentProcessed` should keep an inbox table of processed message IDs.

## Notes

- Package versions are in `Directory.Packages.props`. Run `dotnet list package --outdated` and update them if needed.
- Nullable warnings fail the build, because in payment code they are real bugs.
