using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Payments.Application.Webhooks;

/// <summary>
/// Turns one published event into one queued delivery per subscription that wants it.
/// It is one more consumer of the events every other service already gets.
/// </summary>
public sealed class WebhookFanOutHandler(IWebhookStore store, TimeProvider clock, ILogger<WebhookFanOutHandler> logger)
{
    public async Task<int> HandleAsync(Guid eventId, string eventType, string payload, CancellationToken ct)
    {
        var subscriptions = (await store.GetActiveSubscriptionsAsync(ct)).Where(s => s.Wants(eventType)).ToList();
        if (subscriptions.Count == 0)
            return 0;

        var now = clock.GetUtcNow();
        // The envelope partners receive: the event type, when, and the event itself under "data"
        var envelope = new JsonObject
        {
            ["type"] = eventType,
            ["timestamp"] = now.ToString("O"),
            ["data"] = JsonNode.Parse(payload)
        }.ToJsonString(JsonSerializerOptions.Web);

        var deliveries = subscriptions.Select(s => new WebhookDelivery
        {
            Id = Guid.CreateVersion7(),
            SubscriptionId = s.Id,
            EventId = eventId,
            EventType = eventType,
            Payload = envelope,
            Status = WebhookDeliveryStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now
        }).ToList();

        var created = await store.AddDeliveriesAsync(deliveries, ct);
        logger.LogInformation("Event {EventId} ({EventType}) queued for {Count} webhook subscription(s)", eventId, eventType, created);
        return created;
    }
}
