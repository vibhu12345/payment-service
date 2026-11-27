# ADR 0011: Cache customer profiles with HybridCache

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 11](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-11-cache-customer-profiles-with-hybridcache)

## Context and decision

The profile (account type and limit) comes from a Customer service. I cache it with `HybridCache`: an in-memory level on each server, plus Redis when configured, with a five-minute expiry.

## Why

- Most payments need no network call for the profile, so they are faster and the Customer service gets far less load.
- Stampede protection (only one load per key at a time) stops many requests on the same server loading the same profile together.
- The expiry bounds how stale a profile can be.

## Consequences

- A changed limit can take up to five minutes to apply. If that is too slow, the Customer service publishes a change event and this service removes the entry.
- Stampede protection is per server: ten servers can still load the same profile once each.
- Redis is one more thing to run, and a cache can hide a slow or failing dependency until entries expire.

## Details

- [`src/Payments.Infrastructure/Customers/CachedCustomerProfileProvider.cs`](../../src/Payments.Infrastructure/Customers/CachedCustomerProfileProvider.cs)

## Further reading

[Lesson 6: Caching in .NET](https://www.immortalbrains.com/fullstack-caching).
