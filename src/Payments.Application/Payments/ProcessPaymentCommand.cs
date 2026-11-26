namespace Payments.Application.Payments;

/// <param name="RequestId">The caller's idempotency key (the Idempotency-Key header).</param>
public sealed record ProcessPaymentCommand(string RequestId, string CustomerId, decimal Amount, string Currency);
