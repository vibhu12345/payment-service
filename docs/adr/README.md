# Architecture decision records

Each file records one decision: the context, why I chose it, and the consequences I accept.

| ADR | Decision | Status |
|---|---|---|
| 0001 | [A separate payment microservice](0001-a-separate-payment-microservice.md) | Accepted |
| 0002 | [Domain-driven design for the payment rules](0002-domain-driven-design-for-the-payment-rules.md) | Accepted |
| 0003 | [Clean architecture inside the service](0003-clean-architecture-inside-the-service.md) | Accepted |
| 0004 | [Dependency injection, options and a fee strategy](0004-dependency-injection-options-and-a-fee-strategy.md) | Accepted |
| 0005 | [Async I/O and an injectable clock](0005-async-i-o-and-an-injectable-clock.md) | Accepted |
| 0006 | [Minimal APIs with Problem Details](0006-minimal-apis-with-problem-details.md) | Accepted |
| 0007 | [Two entry points, and webhooks for partners](0007-two-entry-points-and-webhooks-for-partners.md) | Accepted |
| 0008 | [Entra ID tokens, and trust nothing the caller says about money](0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md) | Accepted |
| 0009 | [Exactly once with a claim-first idempotency filter](0009-exactly-once-with-a-claim-first-idempotency-filter.md) | Accepted |
| 0010 | [SQL Server with EF Core](0010-sql-server-with-ef-core.md) | Accepted |
| 0011 | [Cache customer profiles with FusionCache behind HybridCache](0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md) | Accepted |
| 0012 | [Resilience on every outgoing call](0012-resilience-on-every-outgoing-call.md) | Accepted |
| 0013 | [Publish events through a transactional outbox](0013-publish-events-through-a-transactional-outbox.md) | Accepted |
| 0014 | [Observability from day one](0014-observability-from-day-one.md) | Accepted |
| 0015 | [Unit tests plus integration tests on a real database](0015-unit-tests-plus-integration-tests-on-a-real-database.md) | Accepted |
| 0016 | [Azure Container Apps with managed identity](0016-azure-container-apps-with-managed-identity.md) | Accepted |
| 0017 | [Terraform and pipelines for every change](0017-terraform-and-pipelines-for-every-change.md) | Accepted |

## Adding a new ADR

1. Copy the newest file and give it the next number.
2. Fill in the context, the decision, why, and the consequences.
3. Open a pull request with the ADR and the code it describes, so both are reviewed together.
4. Never edit an accepted ADR to reverse it. Write a new one, and mark the old one `Superseded by ADR NNNN`.
