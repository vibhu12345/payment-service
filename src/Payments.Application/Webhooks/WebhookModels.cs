namespace Payments.Application.Webhooks;

/// <summary>
/// A partner's registered endpoint. Callers never send a URL with a payment: they register one in advance,
/// and we check it once, here, instead of trusting a URL on every request.
/// </summary>
public sealed class WebhookSubscription
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string Url { get; set; } = null!;

    /// <summary>"whsec_" + base64 key, as in the Standard Webhooks spec. Shown to the partner once, at creation.</summary>
    public string Secret { get; set; } = null!;

    /// <summary>Comma-separated event types, such as "PaymentProcessed,PaymentRejected".</summary>
    public string EventTypes { get; set; } = null!;

    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public bool Wants(string eventType) =>
        EventTypes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(eventType, StringComparer.Ordinal);
}

public enum WebhookDeliveryStatus
{
    Pending = 0,
    Succeeded = 1,
    Failed = 2   // gave up after the last attempt; can be replayed
}

/// <summary>One event for one subscription. Retried until it succeeds or runs out of attempts.</summary>
public sealed class WebhookDelivery
{
    public Guid Id { get; set; }
    public Guid SubscriptionId { get; set; }

    /// <summary>The event's ID (the outbox message ID). Unique per subscription, so an event is queued once.</summary>
    public Guid EventId { get; set; }

    public string EventType { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public WebhookDeliveryStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}
