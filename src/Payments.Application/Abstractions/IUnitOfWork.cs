namespace Payments.Application.Abstractions;

public interface IUnitOfWork
{
    /// <summary>
    /// Saves all changes in one transaction.
    /// Throws <see cref="Exceptions.DuplicateRequestException"/> when the request ID already exists.
    /// </summary>
    Task SaveChangesAsync(CancellationToken ct);
}
