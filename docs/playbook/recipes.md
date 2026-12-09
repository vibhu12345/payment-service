# Recipes

Step-by-step instructions for the common changes. Each step names a file in this repository to copy, what to change, and how to check it. Follow the steps in order. Build after each layer.

Copy the pattern from the reference file. Do not invent a new pattern, package or API. If you are not sure an API exists, search the repository for it first (`grep -rn "Name" src`).

## Recipe A: a new write use case (for example, "refund a payment")

| Step | Layer | Copy from | Change |
|---|---|---|---|
| 1 | Domain | `src/Payments.Domain/Payments/Payment.cs` | Add the entity or a method on the existing one. A static `Create` (or a method such as `Refund`) checks every rule and throws a `DomainException` subclass. No public setters. |
| 2 | Domain | `src/Payments.Domain/Exceptions/DomainException.cs` | One `sealed` exception class per business rule that can fail, deriving from `DomainException`, with a clear message. Errors that are not business rules (not found, bad input) go in `src/Payments.Application/Exceptions/ApplicationExceptions.cs`. |
| 3 | Application | `src/Payments.Application/Payments/ProcessPaymentCommand.cs` | A `sealed record` command with the request ID as the first field. |
| 4 | Application | `src/Payments.Application/Payments/ProcessPaymentValidator.cs` | A static `ThrowIfInvalid` that collects every error into a `RequestValidationException`. |
| 5 | Application | `src/Payments.Application/Payments/PaymentProcessed.cs` | The event record, with a static `From(entity)`. |
| 6 | Application | `src/Payments.Application/Payments/ProcessPaymentHandler.cs` | A `sealed` handler: validate, load, apply the domain method, `Add`/update through the repository, `outbox.Enqueue(event)`, then `unitOfWork.SaveChangesAsync(ct)` once. |
| 7 | Application | `src/Payments.Application/DependencyInjection.cs` | `services.AddScoped<YourHandler>();` |
| 8 | Infrastructure | `src/Payments.Infrastructure/Persistence/Configurations/PaymentConfiguration.cs` | Money with `HasPrecision(18, 2)`, required fields, and a unique index on the request ID (`HasIndex(...).IsUnique()`). |
| 9 | Infrastructure | `src/Payments.Infrastructure/Persistence/PaymentsDbContext.cs`, `EfPaymentRepository.cs` | A `DbSet` and repository methods, only if the entity is new. |
| 10 | Api | `src/Payments.Api/Contracts/PaymentContracts.cs` | Request and response records. The request never carries a price, fee or account type. |
| 11 | Api | `src/Payments.Api/Endpoints/PaymentEndpoints.cs` | `MapPost` with `.RequireAuthorization(...)`, `.WithIdempotency()`, `.WithName(...)`, `.ProducesValidationProblem()`, `.ProducesProblem(409)`, `.ProducesProblem(422)`. Return `TypedResults`. |
| 12 | Api | `src/Payments.Api/Auth/AuthPolicies.cs` | A policy, if the use case needs a new permission. |
| 13 | Api | `src/Payments.Api/ErrorHandling/ApiExceptionHandler.cs` | Map each new exception to a status code (usually 422). |
| 14 | Tests | `tests/Payments.UnitTests/ProcessPaymentHandlerTests.cs` | One test per FR and per business rule, using the fakes in `tests/Payments.UnitTests/Fakes/Fakes.cs`. |
| 15 | Tests | `tests/Payments.IntegrationTests/PaymentsApiTests.cs` | Success, a retry with the same key (replayed), the same key with a different body (422), no token (401), a business rejection (422). |
| 16 | Docs | `docs/rfc/`, `docs/adr/`, `README.md` | The RFC section, any new ADR, and the new endpoint in the README. |

Check after steps 2, 7, 9 and 13: `dotnet build -warnaserror`. Check after steps 14 and 15: `dotnet test`.

## Recipe B: a new read endpoint

1. Copy `src/Payments.Application/Payments/GetPaymentHandler.cs`. Read with `AsNoTracking()` in the repository (copy `GetByRequestIdAsync` in `src/Payments.Infrastructure/Persistence/EfPaymentRepository.cs`). Return `null` when not found.
2. Copy `GetPaymentAsync` in `src/Payments.Api/Endpoints/PaymentEndpoints.cs`: `MapGet`, `.RequireAuthorization(AuthPolicies.PaymentsRead)`, return `Results<Ok<T>, NotFound>`.
3. No `.WithIdempotency()`: reads are safe to repeat.
4. Add a unit test and an integration test (found, not found, no token).

## Recipe C: a new command from a queue

1. Add the queue in `infra/servicebus.tf` (copy `payment_commands`, including the Data Receiver role for the app's identity).
2. Copy `src/Payments.Api/Messaging/PaymentCommandConsumer.cs` (transport only: dead-letter bad messages, complete after success, abandon on unexpected errors).
3. Copy `src/Payments.Api/Messaging/ProcessPaymentMessageHandler.cs`: stage an inbox row with `IInbox.MarkHandled` before the work, so it commits in the same `SaveChangesAsync` as the work; call the same Application handler as the API; turn rejections into an event in the same save.
4. Register both in `src/Payments.Api/Messaging/MessagingServiceCollectionExtensions.cs`, behind an `Enabled` setting.
5. Copy the tests in `tests/Payments.UnitTests/ProcessPaymentMessageHandlerTests.cs`: processed, redelivered, rejected once, a failed save, two deliveries at once, an ID reused with a different body.

## Recipe D: a new outgoing HTTP call

1. Put the interface in Application (copy `ICustomerProfileProvider` in `src/Payments.Application/Customers/CustomerProfile.cs`), and the client in Infrastructure (copy `src/Payments.Infrastructure/Customers/CustomerSources.cs`).
2. Register it with `AddHttpClient<...>().AddStandardResilienceHandler()` in `src/Payments.Infrastructure/DependencyInjection.cs`.
3. Cache reference data through the `HybridCache` interface (copy `CachedCustomerProfileProvider.cs`). FusionCache is the implementation, set up once in `AddCaching`: expiry, fail-safe and timeouts come from its defaults.
4. If the URL comes from a user or a partner, use the SSRF guard (copy `src/Payments.Infrastructure/Webhooks/SafeWebhookHandler.cs`).

## Recipe E: a new setting

1. An options class with `SectionName` (copy `src/Payments.Application/Idempotency/IdempotencyOptions.cs`).
2. `AddOptions<T>().Bind(...).Validate(...).ValidateOnStart()` in the layer's `DependencyInjection.cs`.
3. A default in `src/Payments.Api/appsettings.json`.
4. The environment variable in `infra/containerapp.tf` (`Section__Name`), and a row in the README's settings table.

## Recipe F: a new Azure resource

1. A new `.tf` file in `infra/` (copy `servicebus.tf` or `sql.tf`). Name resources from `local.name` and set `tags = local.tags` (see `infra/main.tf`).
2. Grant the app's managed identity a role. Never add a password or a connection string with a key.
3. Pass its address to the app in `infra/containerapp.tf`.
4. Add an ADR that says why the resource is needed.

## Never

- `.Result`, `.Wait()`, `async void`, or `DateTime.UtcNow` (use `TimeProvider`).
- `new HttpClient()` (use `IHttpClientFactory`).
- `throw new Exception(...)` (use a specific exception).
- `float` or `double` for money (use `decimal`).
- Publishing an event directly from a handler (use the outbox).
- Business rules in an endpoint or a consumer.
- A package that is not in `Directory.Packages.props`, unless an ADR says why.
- Secrets, keys, passwords or personal data in code, `appsettings*.json`, logs or tests.
- Deleting, skipping or weakening a test to make it pass.
