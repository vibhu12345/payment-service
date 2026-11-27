# ADR 0007: Two entry points, and webhooks for partners

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 7](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-7-two-entry-points-and-webhooks-for-partners)

## Context and decision

I give the service two ways in, and both run the same `ProcessPaymentHandler`. Callers who wait for the answer, such as a checkout screen, use `POST /payments`. Callers who do not wait, such as batch jobs, a saga orchestrator or a bursty producer, send a command to the `payment-commands` queue. I use a queue, not a topic: a topic is for events that many subscribers may read, while a command must be handled exactly once.

|   | HTTP API | Command queue |
|---|---|---|
| Request ID | The `Idempotency-Key` header | The Service Bus `MessageId` |
| Duplicates | The idempotency filter, then the unique index | An inbox row for the `MessageId`, saved in the same transaction as the work; Service Bus duplicate detection; then the unique index |
| Success | `201 Created` with the payment | A `PaymentProcessed` event |
| Business rejection | `400` or `422` Problem Details | A `PaymentRejected` event, with a reason |
| Unexpected error | `500`; the client retries with the same key | The message goes back on the queue; after 10 deliveries, to the dead-letter queue |

## Why

- An HTTP caller gets the result, or a clear error, in the same call. That is what a person at a checkout needs.
- A queue caller does not depend on the payment service being up at that moment: the message waits until the service is back.
- The queue levels the load (absorbs bursts), so a spike of batch payments cannot overwhelm the service.
- Because the business logic lives in Application, not in the endpoint, the second entry point is a thin adapter: no business rule is written twice.

## Consequences

- A queue caller has no response. It must listen for `PaymentProcessed` or `PaymentRejected`, and match them by request ID.
- Two paths to operate and monitor, including a dead-letter queue that someone must watch.
- Service Bus delivers at least once, so the queue handler must be idempotent too. It uses an inbox table, not the HTTP claim-first store (see below).
- Two deliveries of one message can run at once. Both do the work, and the second rolls back at commit. That wastes a little work, but nothing is charged or published twice.
- The inbox grows with every message. A clean-up job must delete rows older than the redelivery window.

## Details

Where does the queue code go? An endpoint and a queue listener are both inbound adapters, so I put the queue code in `Payments.Api/Messaging`, next to the endpoints. Each entry point does the edge jobs its own way, and both call the same Application handler:

| Job | HTTP | Queue |
|---|---|---|
| Receive | The endpoint | `PaymentCommandConsumer` |
| Idempotency | `IdempotencyFilter`: claim first, in its own transaction | `ProcessPaymentMessageHandler`: an inbox row, in the same transaction as the work |
| Errors become a reply | `ApiExceptionHandler`: Problem Details | `ProcessPaymentMessageHandler`: a `PaymentRejected` event |
| Business logic | `ProcessPaymentHandler` (Application) | `ProcessPaymentHandler` (Application) |

Both run in one container, so HTTP and queue load scale together. If that ever hurts, I move `Messaging/` into its own worker project and scale it on queue length.

Why an inbox, and not the claim-first store the HTTP filter uses? Claim first commits the claim, then the work, then "done": three transactions. If the process crashes after the work but before "done", the redelivery finds no record and does the work again. For a payment, the unique index stops a second charge. For a rejection, nothing stops a second `PaymentRejected`.

An inbox (a table of the messages a consumer has handled) closes that gap. The handler adds the inbox row to the same transaction as the payment, or as the rejection event:

|   | Claim first (HTTP) | Inbox (queue) |
|---|---|---|
| Transactions | Three: claim, work, done | One: the work and the inbox row together |
| A crash between the work and "done" | A redelivery can publish a second rejection | Cannot happen: both commit, or neither does |
| Two copies at once | The second waits: 409 for HTTP | Both run; the second rolls back on the inbox key |
| Why this path needs it | A retry must get a 409 or the stored response | Nobody waits for a response, so no stored response and no "in progress" state |

The message handler stages the inbox row first, so the payment handler's save commits it with the payment:

- [`src/Payments.Api/Messaging/ProcessPaymentMessageHandler.cs`](../../src/Payments.Api/Messaging/ProcessPaymentMessageHandler.cs)

A message ID reused for a different command is a sender bug. The consumer dead-letters it, and publishes no event: a `PaymentRejected` with that ID would tell subscribers that the original payment failed.

The consumer only deals with the transport: complete, retry or dead-letter:

- [`src/Payments.Api/Messaging/PaymentCommandConsumer.cs`](../../src/Payments.Api/Messaging/PaymentCommandConsumer.cs)

- [`infra/servicebus.tf`](../../infra/servicebus.tf)

Queue callers inside our Azure estate subscribe to the events. External partners, who cannot join our Service Bus, need results pushed to them over HTTPS. The obvious answer is a callback: the caller sends a URL with each payment, and the service calls it when done. I do not do that. Instead, partners register an endpoint once, and a webhook dispatcher delivers the events to it:

|   | Callback URL in each request | Webhook dispatcher (what I build) |
|---|---|---|
| Where the URL comes from | Any caller, on every request | Registered in advance, by someone with the `Webhooks.Manage` permission |
| SSRF (tricking our server into calling an internal address, such as the cloud metadata endpoint) | Every request is a chance to point us at an internal address | Checked at registration (https only, no private addresses), and every address checked again just before connecting; no redirects |
| Can the partner trust the call? | Only if each caller arranges something | Every request is signed (Standard Webhooks: `webhook-id`, `webhook-timestamp`, `webhook-signature`) |
| The partner is down | The result is lost, or the payment code blocks retrying | The delivery is stored and retried for about 30 hours, then marked Failed and can be replayed |
| Duplicates | Up to each receiver | Each event is queued once per subscription, and `webhook-id` stays the same on every retry |
| Effect on payment code | Payment code must call out and handle failures | None: the dispatcher is one more consumer of the events on the topic |

### Why

- Partners get results without joining our Service Bus, over plain HTTPS.
- The payment path stays fast and simple: it publishes events, as before, and never calls partner URLs.
- Signing, retries and replay are built once, for every partner and every event type.

### Consequences

- More to run: two tables, a fan-out consumer, a delivery processor and an admin API.
- Partners must verify signatures and drop duplicates, and get their endpoint registered before they can receive anything.
- Signing secrets live in the database (encrypted at rest by Azure SQL). Stricter setups keep them in Key Vault.
- A partner that is down for longer than the retry schedule needs a replay, or a status endpoint to catch up.

Every call is signed, so the partner can check it came from us and was not changed:

- [`src/Payments.Application/Webhooks/WebhookSignature.cs`](../../src/Payments.Application/Webhooks/WebhookSignature.cs)

The SSRF guard checks every address at connect time, so a public host name that is later pointed at an internal address is still refused:

- [`src/Payments.Infrastructure/Webhooks/SafeWebhookHandler.cs`](../../src/Payments.Infrastructure/Webhooks/SafeWebhookHandler.cs)

A failed delivery waits longer before each retry, so a partner that is down for hours still gets every event without being flooded:

- [`src/Payments.Application/Webhooks/WebhookRetrySchedule.cs`](../../src/Payments.Application/Webhooks/WebhookRetrySchedule.cs)

## Further reading

[Lesson 9: Event-Driven Design: Messaging, Outbox, Sagas and CQRS](https://www.immortalbrains.com/fullstack-event-driven); [Lesson 4: Building Web APIs with ASP.NET Core](https://www.immortalbrains.com/fullstack-aspnetcore-apis); [Lesson 12: Identity and Security](https://www.immortalbrains.com/fullstack-identity-security).
