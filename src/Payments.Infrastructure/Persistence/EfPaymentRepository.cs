using Microsoft.EntityFrameworkCore;
using Payments.Application.Abstractions;
using Payments.Domain.Payments;

namespace Payments.Infrastructure.Persistence;

internal sealed class EfPaymentRepository(PaymentsDbContext db) : IPaymentRepository
{
    public Task<Payment?> GetByRequestIdAsync(string requestId, CancellationToken ct) =>
        db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.RequestId == requestId, ct);

    public void Add(Payment payment) => db.Payments.Add(payment);
}
