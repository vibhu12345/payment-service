namespace Payments.Application.Webhooks;

/// <summary>The port for webhook data. Infrastructure implements it with EF Core.</summary>
public interface IWebhookStore
{
    Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsAsync(CancellationToken ct);

    /// <summary>Queues deliveries. Ones that already exist (same subscription and event) are skipped.</summary>
    Task<int> AddDeliveriesAsync(IReadOnlyList<WebhookDelivery> deliveries, CancellationToken ct);

    Task AddSubscriptionAsync(WebhookSubscription subscription, CancellationToken ct);
    Task<IReadOnlyList<WebhookSubscription>> ListSubscriptionsAsync(CancellationToken ct);
    Task<bool> DeactivateSubscriptionAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<WebhookDelivery>> ListDeliveriesAsync(Guid subscriptionId, WebhookDeliveryStatus? status, CancellationToken ct);

    /// <summary>Puts a delivery back in the queue, with its attempts reset.</summary>
    Task<bool> ReplayDeliveryAsync(Guid deliveryId, CancellationToken ct);
}
