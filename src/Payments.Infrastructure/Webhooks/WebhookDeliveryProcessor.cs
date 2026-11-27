using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payments.Application.Webhooks;
using Payments.Infrastructure.Persistence;

namespace Payments.Infrastructure.Webhooks;

/// <summary>
/// Delivers queued webhooks. Like the outbox processor, several instances can run at once:
/// each claims a batch with UPDLOCK and READPAST, and a lease (LockedUntil) frees the batch if an instance dies.
/// A failed delivery waits longer before each retry; after the last attempt it is marked Failed and can be replayed.
/// </summary>
internal sealed class WebhookDeliveryProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<WebhookOptions> options,
    TimeProvider clock,
    ILogger<WebhookDeliveryProcessor> logger) : BackgroundService
{
    private readonly WebhookOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.PollInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                int claimed;
                do { claimed = await ProcessBatchAsync(stoppingToken); }
                while (claimed == _options.BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Webhook batch failed; will retry on the next tick");
            }
        }
    }

    private async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<WebhookSender>();

        var now = clock.GetUtcNow();
        var lockedUntil = now + _options.LockDuration;
        var batchSize = _options.BatchSize;
        var pending = nameof(WebhookDeliveryStatus.Pending);

        var deliveries = await db.Set<WebhookDelivery>()
            .FromSql($"""
                WITH batch AS (
                    SELECT TOP ({batchSize}) *
                    FROM WebhookDeliveries WITH (ROWLOCK, UPDLOCK, READPAST)
                    WHERE Status = {pending}
                      AND NextAttemptAt <= {now}
                      AND (LockedUntil IS NULL OR LockedUntil < {now})
                    ORDER BY NextAttemptAt
                )
                UPDATE batch SET LockedUntil = {lockedUntil}
                OUTPUT inserted.*;
                """)
            .ToListAsync(ct);
        if (deliveries.Count == 0)
            return 0;

        var subscriptionIds = deliveries.Select(d => d.SubscriptionId).Distinct().ToList();
        var subscriptions = await db.Set<WebhookSubscription>().AsNoTracking()
            .Where(s => subscriptionIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        foreach (var delivery in deliveries)
        {
            if (!subscriptions.TryGetValue(delivery.SubscriptionId, out var subscription) || !subscription.IsActive)
            {
                delivery.Status = WebhookDeliveryStatus.Failed;
                delivery.LastError = "The subscription is no longer active.";
                delivery.LockedUntil = null;
                continue;
            }

            var result = await sender.SendAsync(subscription, delivery, ct);
            delivery.Attempts++;
            delivery.LastStatusCode = result.StatusCode;
            delivery.LockedUntil = null;

            if (result.Success)
            {
                delivery.Status = WebhookDeliveryStatus.Succeeded;
                delivery.DeliveredAt = clock.GetUtcNow();
                delivery.LastError = null;
                continue;
            }

            delivery.LastError = result.Error is { Length: > 2000 } error ? error[..2000] : result.Error;
            if (WebhookRetrySchedule.NextDelay(delivery.Attempts, _options.MaxAttempts) is { } delay)
            {
                delivery.NextAttemptAt = clock.GetUtcNow() + delay;
                logger.LogWarning("Webhook {DeliveryId} to {Subscription} failed (attempt {Attempts}): {Error}; next try in {Delay}",
                    delivery.Id, subscription.Name, delivery.Attempts, result.Error, delay);
            }
            else
            {
                delivery.Status = WebhookDeliveryStatus.Failed;
                logger.LogError("Webhook {DeliveryId} to {Subscription} failed {Attempts} times and was given up; it can be replayed",
                    delivery.Id, subscription.Name, delivery.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        return deliveries.Count;
    }
}
