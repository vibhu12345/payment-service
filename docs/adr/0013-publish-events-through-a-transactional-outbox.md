# ADR 0013: Publish events through a transactional outbox

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 13](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-13-publish-events-through-a-transactional-outbox)

## Context and decision

Saving to SQL Server and publishing to Service Bus cannot be one transaction. So I save the event to an `OutboxMessages` table in the same transaction as the payment, and a background service publishes it afterwards.

## Why

- No lost events and no ghost events: the event exists if, and only if, the payment does.
- Publishing can retry for as long as Service Bus is down, without failing the payment.
- Several instances can publish at once without taking the same rows (`UPDLOCK`, `READPAST`).

## Consequences

- Delivery is at least once: a message can arrive twice. Consumers must drop repeats, with the stable `MessageId`, Service Bus duplicate detection and an inbox table.
- Events arrive a little later than the payment (the polling interval).
- One more table and background job to run, monitor and clean up.
- Change data capture (CDC, reading the database's change log) avoids the polling, but adds tooling and ties consumers to table shapes.

## Details

The handler adds the payment and its event to the same unit of work:

- [`src/Payments.Application/Payments/ProcessPaymentHandler.cs`](../../src/Payments.Application/Payments/ProcessPaymentHandler.cs)

The background processor claims a batch, then publishes each message with a stable ID:

```sql
WITH batch AS (
    SELECT TOP (@batchSize) *
    FROM OutboxMessages WITH (ROWLOCK, UPDLOCK, READPAST)
    WHERE ProcessedAt IS NULL
      AND Attempts < @maxAttempts
      AND (LockedUntil IS NULL OR LockedUntil < @now)
    ORDER BY OccurredAt
)
UPDATE batch SET LockedUntil = @lockedUntil
OUTPUT inserted.*;
```

- [`src/Payments.Infrastructure/Messaging/ServiceBusEventPublisher.cs`](../../src/Payments.Infrastructure/Messaging/ServiceBusEventPublisher.cs)

## Further reading

[Lesson 9: Event-Driven Design: Messaging, Outbox, Sagas and CQRS](https://www.immortalbrains.com/fullstack-event-driven).
