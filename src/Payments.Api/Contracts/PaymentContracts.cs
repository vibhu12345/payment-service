using Payments.Application.Payments;

namespace Payments.Api.Contracts;

/// <summary>The request body. The account type is not here: it comes from the customer's profile.</summary>
public sealed record CreatePaymentRequest(string CustomerId, decimal Amount, string Currency);

public sealed record PaymentResponse(
    Guid PaymentId,
    string RequestId,
    string CustomerId,
    decimal Amount,
    string Currency,
    decimal Fee,
    DateTimeOffset CreatedAt)
{
    public static PaymentResponse From(PaymentResult r) =>
        new(r.PaymentId, r.RequestId, r.CustomerId, r.Amount, r.Currency, r.Fee, r.CreatedAt);
}
