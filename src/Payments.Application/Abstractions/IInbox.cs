namespace Payments.Application.Abstractions;

/// <summary>
/// Remembers which messages a consumer has already handled (the inbox pattern).
/// The "handled" record is saved by <see cref="IUnitOfWork"/> in the same transaction as the work,
/// so the work and the record commit together, or not at all.
/// </summary>
public interface IInbox
{
    /// <summary>The record for a message this consumer has already handled, or null.</summary>
    Task<InboxRecord?> FindAsync(string consumer, string messageId, CancellationToken ct);

    /// <summary>
    /// Stages the record. It is saved by the next <see cref="IUnitOfWork.SaveChangesAsync"/>.
    /// Calling it again before the save updates the staged outcome.
    /// If another delivery saved the same message first, that save throws
    /// <see cref="Exceptions.DuplicateRequestException"/> and nothing in it is kept.
    /// </summary>
    void MarkHandled(string consumer, string messageId, string requestHash, string outcome);
}

/// <summary>What the inbox knows about a handled message.</summary>
public sealed record InboxRecord(string RequestHash, string Outcome);
