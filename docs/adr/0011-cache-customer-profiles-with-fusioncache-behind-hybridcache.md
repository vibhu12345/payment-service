# ADR 0011: Cache customer profiles with FusionCache behind HybridCache

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 11](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-11-cache-customer-profiles-with-fusioncache-behind-hybridcache)

## Context and decision

The profile (account type and limit) comes from a Customer service. I cache it with a two-level cache: an in-memory level on each server, plus Redis when configured, with a five-minute expiry.

My code depends on Microsoft's `HybridCache` interface. FusionCache (an open-source library) is the implementation behind it. It adds what the built-in implementation lacks:

- Fail-safe: if the Customer service fails, it serves the last good profile, for up to 30 minutes, instead of failing the payment.
- Timeouts: with a stale profile to fall back on, it waits at most 500 ms for the service, and refreshes the cache in the background.
- Eager refresh: a hot entry is refreshed in the background before it expires, so busy keys rarely miss.
- A backplane: when one instance removes or changes an entry, a Redis message tells every other instance to drop its in-memory copy.

## Why

- Most payments need no network call for the profile, so they are faster and the Customer service gets far less load.
- Stampede protection (only one load per key at a time) stops many requests loading the same profile together.
- A short outage of the Customer service no longer stops payments.
- The backplane keeps instances in step, so removing a changed profile takes effect everywhere at once.
- The code only knows `HybridCache`, so I can swap back to the built-in implementation with a change to the setup code alone.

## Consequences

- Fail-safe means a payment can use a profile up to 30 minutes old while the service is down. A limit lowered in that window is missed. For a stricter business, I would turn fail-safe off for limits and fail the payment instead.
- A changed limit can take up to five minutes to apply. If that is too slow, the Customer service publishes a change event and this service removes the entry.
- FusionCache is a third-party library: one more dependency to keep up to date, instead of a Microsoft package.
- Redis is one more thing to run.

## Details

- [`src/Payments.Infrastructure/Customers/CachedCustomerProfileProvider.cs`](../../src/Payments.Infrastructure/Customers/CachedCustomerProfileProvider.cs)

## Further reading

[Lesson 6: Caching in .NET](https://www.immortalbrains.com/fullstack-caching).
