using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Payments.Application.Webhooks;
using Payments.Infrastructure.Persistence;

namespace Payments.Infrastructure.Webhooks;

internal sealed class EfWebhookStore(PaymentsDbContext db, TimeProvider clock) : IWebhookStore
{
    public async Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsAsync(CancellationToken ct) =>
        await db.Set<WebhookSubscription>().AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);

    public async Task<int> AddDeliveriesAsync(IReadOnlyList<WebhookDelivery> deliveries, CancellationToken ct)
    {
        var eventIds = deliveries.Select(d => d.EventId).Distinct().ToList();
        var existing = await db.Set<WebhookDelivery>().AsNoTracking()
            .Where(d => eventIds.Contains(d.EventId))
            .Select(d => new { d.SubscriptionId, d.EventId })
            .ToListAsync(ct);

        var toAdd = deliveries.Where(d => !existing.Any(e => e.SubscriptionId == d.SubscriptionId && e.EventId == d.EventId)).ToList();
        if (toAdd.Count == 0)
            return 0;

        db.Set<WebhookDelivery>().AddRange(toAdd);
        try
        {
            await db.SaveChangesAsync(ct);
            return toAdd.Count;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another instance queued the same event at the same moment: it is already done
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    public async Task AddSubscriptionAsync(WebhookSubscription subscription, CancellationToken ct)
    {
        db.Set<WebhookSubscription>().Add(subscription);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<WebhookSubscription>> ListSubscriptionsAsync(CancellationToken ct) =>
        await db.Set<WebhookSubscription>().AsNoTracking().OrderBy(s => s.CreatedAt).ToListAsync(ct);

    public async Task<bool> DeactivateSubscriptionAsync(Guid id, CancellationToken ct) =>
        await db.Set<WebhookSubscription>().Where(s => s.Id == id && s.IsActive)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), ct) == 1;

    public async Task<IReadOnlyList<WebhookDelivery>> ListDeliveriesAsync(Guid subscriptionId, WebhookDeliveryStatus? status, CancellationToken ct) =>
        await db.Set<WebhookDelivery>().AsNoTracking()
            .Where(d => d.SubscriptionId == subscriptionId && (status == null || d.Status == status))
            .OrderByDescending(d => d.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

    public async Task<bool> ReplayDeliveryAsync(Guid deliveryId, CancellationToken ct) =>
        await db.Set<WebhookDelivery>().Where(d => d.Id == deliveryId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Status, WebhookDeliveryStatus.Pending)
                .SetProperty(d => d.Attempts, 0)
                .SetProperty(d => d.NextAttemptAt, clock.GetUtcNow())
                .SetProperty(d => d.LockedUntil, (DateTimeOffset?)null), ct) == 1;
}
