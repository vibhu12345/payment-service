using Payments.Domain.Payments;

namespace Payments.Application.Payments;

/// <summary>
/// Integration event published to other services. It is a public contract:
/// add fields freely, but never rename or remove one without a new version.
/// </summary>
public sealed record PaymentProcessed(
    Guid PaymentId,
    string RequestId,
    string CustomerId,
    decimal Amount,
    string Currency,
    decimal Fee,
    DateTimeOffset OccurredAt)
{
    public static PaymentProcessed From(Payment payment) => new(
        payment.Id, payment.RequestId, payment.CustomerId, payment.Amount,
        payment.Currency, payment.Fee, payment.CreatedAt);
}
