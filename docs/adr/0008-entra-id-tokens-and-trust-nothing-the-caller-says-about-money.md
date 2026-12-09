# ADR 0008: Entra ID tokens, and trust nothing the caller says about money

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 8](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-8-entra-id-tokens-and-trust-nothing-the-caller-says-about-money)

## Context and decision

Callers sign in with Microsoft Entra ID and send a JWT (a signed token that says who they are and what they may do). The API checks its issuer, audience, lifetime and signature, then a policy checks the permission. I read the account type, which decides the fee, from the customer's profile, never from the request.

## Why

- No passwords or user tables in the service: the identity provider does sign-in, MFA and token signing.
- Users get a scope (`Payments.Write`, a permission the user granted to the app); other services get an app role (a permission given to an application). One policy accepts both.
- Taking pricing data from the server side closes the "send PREMIUM, pay less" hole in the original code.

## Consequences

- The service depends on the identity provider, and on correct token settings (authority and audience). A wrong setting rejects every call.
- One extra lookup per payment for the profile; [ADR 11: caching](0011-cache-customer-profiles-with-fusioncache-behind-hybridcache.md) caches it.
- Every client must obtain and refresh tokens, which is more work for callers than an API key.

## Details

- [`src/Payments.Api/Program.cs`](../../src/Payments.Api/Program.cs)

## Further reading

[Lesson 12: Identity and Security](https://www.immortalbrains.com/fullstack-identity-security).
