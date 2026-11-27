namespace Payments.Application.Payments;

/// <summary>
/// Integration event for a payment command that was refused (bad request, unknown customer, over the limit).
/// Queue callers cannot get an HTTP error back, so they learn the outcome from this event.
/// </summary>
public sealed record PaymentRejected(
    string RequestId,
    string? CustomerId,
    decimal Amount,
    string? Currency,
    string Reason,
    string Detail,
    DateTimeOffset OccurredAt);
