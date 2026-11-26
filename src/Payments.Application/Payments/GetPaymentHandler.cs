using Payments.Application.Abstractions;

namespace Payments.Application.Payments;

public sealed class GetPaymentHandler(IPaymentRepository payments)
{
    public async Task<PaymentResult?> HandleAsync(string requestId, CancellationToken ct)
    {
        var payment = await payments.GetByRequestIdAsync(requestId, ct);
        return payment is null ? null : PaymentResult.From(payment, isReplay: false);
    }
}
