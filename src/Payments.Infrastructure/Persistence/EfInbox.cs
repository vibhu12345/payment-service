using Microsoft.EntityFrameworkCore;
using Payments.Application.Abstractions;
using Payments.Infrastructure.Inbox;

namespace Payments.Infrastructure.Persistence;

/// <summary>
/// The inbox lives in the same <see cref="PaymentsDbContext"/> as the payments and the outbox,
/// so one SaveChanges commits the work, its events and the "handled" record together.
/// </summary>
internal sealed class EfInbox(PaymentsDbContext db, TimeProvider clock) : IInbox
{
    public async Task<InboxRecord?> FindAsync(string consumer, string messageId, CancellationToken ct) =>
        await db.Set<InboxMessage>().AsNoTracking()
            .Where(m => m.Consumer == consumer && m.MessageId == messageId)
            .Select(m => new InboxRecord(m.RequestHash, m.Outcome))
            .FirstOrDefaultAsync(ct);

    public void MarkHandled(string consumer, string messageId, string requestHash, string outcome)
    {
        var staged = db.Set<InboxMessage>().Local
            .FirstOrDefault(m => m.Consumer == consumer && m.MessageId == messageId);
        if (staged is not null)
        {
            staged.Outcome = outcome;   // not saved yet: update the staged row
            return;
        }

        db.Set<InboxMessage>().Add(new InboxMessage
        {
            Consumer = consumer,
            MessageId = messageId,
            RequestHash = requestHash,
            Outcome = outcome,
            HandledAt = clock.GetUtcNow()
        });
    }
}
