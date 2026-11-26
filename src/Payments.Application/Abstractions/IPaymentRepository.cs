using Payments.Domain.Payments;

namespace Payments.Application.Abstractions;

public interface IPaymentRepository
{
    Task<Payment?> GetByRequestIdAsync(string requestId, CancellationToken ct);
    void Add(Payment payment);
}
