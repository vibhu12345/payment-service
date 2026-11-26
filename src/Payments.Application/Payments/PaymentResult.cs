using Payments.Domain.Payments;

namespace Payments.Application.Payments;

/// <param name="IsReplay">True when this request ID was already processed and the stored result is returned.</param>
public sealed record PaymentResult(
    Guid PaymentId,
    string RequestId,
    string CustomerId,
    decimal Amount,
    string Currency,
    decimal Fee,
    DateTimeOffset CreatedAt,
    bool IsReplay)
{
    public static PaymentResult From(Payment payment, bool isReplay) => new(
        payment.Id, payment.RequestId, payment.CustomerId, payment.Amount,
        payment.Currency, payment.Fee, payment.CreatedAt, isReplay);
}
