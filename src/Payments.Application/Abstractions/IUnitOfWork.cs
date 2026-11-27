namespace Payments.Application.Abstractions;

public interface IUnitOfWork
{
    /// <summary>
    /// Saves all changes in one transaction.
    /// Throws <see cref="Exceptions.DuplicateRequestException"/> when the request ID already exists,
    /// or another delivery already saved the same inbox record.
    /// </summary>
    Task SaveChangesAsync(CancellationToken ct);
}
