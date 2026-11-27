namespace Payments.Application.Webhooks;

/// <summary>Settings for webhook delivery ("Webhooks").</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    /// <summary>Fan events out to subscriptions and deliver them.</summary>
    public bool Enabled { get; set; }

    /// <summary>Attempts before a delivery is marked Failed (it can still be replayed).</summary>
    public int MaxAttempts { get; set; } = 8;

    /// <summary>How long to wait for a partner's endpoint to answer.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    public int BatchSize { get; set; } = 50;
    public TimeSpan LockDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Allow http:// URLs. Only for local testing.</summary>
    public bool AllowHttp { get; set; }

    /// <summary>Allow private, loopback and link-local addresses. Only for local testing: this is the SSRF guard.</summary>
    public bool AllowPrivateNetworks { get; set; }

    /// <summary>Event types partners can subscribe to.</summary>
    public static readonly string[] KnownEventTypes = ["PaymentProcessed", "PaymentRejected"];
}
