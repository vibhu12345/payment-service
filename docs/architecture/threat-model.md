# Threat model

Explained in: [Lesson 0](https://www.immortalbrains.com/fullstack-sample-payment-service#threat-model)

A threat model lists how someone could abuse the system, and what stops them. I use STRIDE (six kinds of threat), and I look first at the trust boundaries (lines in the diagrams where data crosses from someone I do not control): the API, the queue, and the webhook calls out to partners.

| Threat (STRIDE) | Example in this service | What stops it |
|---|---|---|
| Spoofing: pretending to be someone else | A service calls `POST /payments` as another client | Entra ID tokens with `scp`/`roles` checks: [ADR 8: Entra ID](../adr/0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md) |
|   | Someone sends a partner a fake payment webhook | Every webhook is signed with HMAC (a keyed hash) and a per-subscription secret: [ADR 7: two entry points](../adr/0007-two-entry-points-and-webhooks-for-partners.md) |
| Tampering: changing data | A retry reuses an idempotency key with a different amount | The stored request hash does not match, so 422: [ADR 9: idempotency filter](../adr/0009-exactly-once-with-a-claim-first-idempotency-filter.md) |
|   | A caller sends `accountType = "PREMIUM"` to pay a lower fee | The service reads the account type from the customer profile: [ADR 8: Entra ID](../adr/0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md) |
| Repudiation: denying an action | A client says it never sent a payment | Each payment stores its request ID and caller; traces and logs record who did what: [ADR 14: observability](../adr/0014-observability-from-day-one.md) |
| Information disclosure: leaking data | Secrets in configuration, or stack traces in error replies | Managed identity, so no passwords in configuration: [ADR 16: Container Apps](../adr/0016-azure-container-apps-with-managed-identity.md); Problem Details without internals: [ADR 6: minimal APIs](../adr/0006-minimal-apis-with-problem-details.md) |
| Denial of service: making it unavailable | A slow customer service ties up every request | Timeouts, retries and a circuit breaker: [ADR 12: resilience](../adr/0012-resilience-on-every-outgoing-call.md); the last good profile from the cache (fail-safe): [ADR 11: caching](../adr/0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md) |
|   | A bad message fails forever on the queue | Max delivery count, then the dead-letter queue: [ADR 7: two entry points](../adr/0007-two-entry-points-and-webhooks-for-partners.md) |
| Elevation of privilege: doing more than allowed | A webhook URL points at an internal address (SSRF, server-side request forgery) | URL rules at registration, a private-IP block on every connection, and no redirects: [ADR 7: two entry points](../adr/0007-two-entry-points-and-webhooks-for-partners.md) |
|   | A client without permission manages webhooks | A separate `Webhooks.Manage` scope: [ADR 8: Entra ID](../adr/0008-entra-id-tokens-and-trust-nothing-the-caller-says-about-money.md) |

Two threats stay open, on purpose:

- Floods of requests. The service has no rate limiting (a cap on requests per caller). I would put it in front, in Azure API Management or Front Door, so it applies to every service.
- Card data. The service never sees card numbers. A payment provider handles them, which keeps the service out of PCI DSS scope (the card industry's security rules).

Review this file when a change adds a trust boundary: a new caller, a new outbound call or a new store.
