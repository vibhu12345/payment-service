using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Payments.Application.Abstractions;
using Payments.Application.Exceptions;

namespace Payments.Infrastructure.Persistence;

internal sealed class EfUnitOfWork(PaymentsDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            // One SaveChanges = one transaction: the payment and its outbox row commit together.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsUniqueViolation(e))
        {
            db.ChangeTracker.Clear();   // drop the rejected entities so the context can be used again
            throw new DuplicateRequestException(e);
        }
    }

    // 2601: duplicate key in a unique index; 2627: unique constraint violation.
    private static bool IsUniqueViolation(DbUpdateException e) =>
        e.InnerException is SqlException { Number: 2601 or 2627 };
}
