using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Payments.Application.Webhooks;

namespace Payments.UnitTests;

public class WebhookSignatureTests
{
    [Fact]
    public void A_signature_verifies_with_the_same_secret_and_content()
    {
        var secret = WebhookSignature.GenerateSecret();
        var signature = WebhookSignature.Sign(secret, "evt-1", 1_795_000_000, """{"type":"PaymentProcessed"}""");

        Assert.StartsWith("v1,", signature);
        Assert.True(WebhookSignature.Verify(secret, "evt-1", 1_795_000_000, """{"type":"PaymentProcessed"}""", signature));
    }

    [Fact]
    public void A_changed_body_timestamp_or_secret_fails_verification()
    {
        var secret = WebhookSignature.GenerateSecret();
        var signature = WebhookSignature.Sign(secret, "evt-1", 1_795_000_000, "{}");

        Assert.False(WebhookSignature.Verify(secret, "evt-1", 1_795_000_000, "{ }", signature));
        Assert.False(WebhookSignature.Verify(secret, "evt-1", 1_795_000_001, "{}", signature));
        Assert.False(WebhookSignature.Verify(WebhookSignature.GenerateSecret(), "evt-1", 1_795_000_000, "{}", signature));
    }

    [Fact]
    public void Secrets_use_the_standard_prefix_and_are_unique()
    {
        var a = WebhookSignature.GenerateSecret();
        Assert.StartsWith("whsec_", a);
        Assert.NotEqual(a, WebhookSignature.GenerateSecret());
    }
}

public class WebhookUrlRulesTests
{
    private static readonly WebhookOptions Strict = new();

    [Theory]
    [InlineData("https://partner.example.com/hooks/payments")]
    [InlineData("https://203.0.113.10/hooks")]
    public void Public_https_urls_are_allowed(string url) => Assert.Null(WebhookUrlRules.Validate(url, Strict));

    [Theory]
    [InlineData("http://partner.example.com/hooks")]   // not https
    [InlineData("https://localhost/hooks")]
    [InlineData("https://127.0.0.1/hooks")]
    [InlineData("https://10.1.2.3/hooks")]
    [InlineData("https://192.168.1.10/hooks")]
    [InlineData("https://169.254.169.254/latest/meta-data")]   // the cloud metadata endpoint
    [InlineData("https://user:pass@partner.example.com/hooks")]
    [InlineData("not a url")]
    public void Unsafe_urls_are_refused(string url) => Assert.NotNull(WebhookUrlRules.Validate(url, Strict));

    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.16.5.4", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.64.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("8.8.8.8", false)]
    public void Private_and_internal_addresses_are_blocked(string address, bool blocked) =>
        Assert.Equal(blocked, WebhookUrlRules.IsBlocked(IPAddress.Parse(address)));
}

public class WebhookRetryScheduleTests
{
    [Fact]
    public void Delays_grow_and_stop_after_the_last_attempt()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), WebhookRetrySchedule.NextDelay(1, 8));
        Assert.Equal(TimeSpan.FromMinutes(5), WebhookRetrySchedule.NextDelay(2, 8));
        Assert.Equal(TimeSpan.FromHours(10), WebhookRetrySchedule.NextDelay(7, 8));
        Assert.Null(WebhookRetrySchedule.NextDelay(8, 8));
    }
}

public class WebhookFanOutHandlerTests
{
    private sealed class FakeWebhookStore : IWebhookStore
    {
        public List<WebhookSubscription> Subscriptions { get; } = [];
        public List<WebhookDelivery> Deliveries { get; } = [];

        public Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<WebhookSubscription>>(Subscriptions.Where(s => s.IsActive).ToList());

        public Task<int> AddDeliveriesAsync(IReadOnlyList<WebhookDelivery> deliveries, CancellationToken ct)
        {
            var added = deliveries.Where(d => !Deliveries.Any(e => e.SubscriptionId == d.SubscriptionId && e.EventId == d.EventId)).ToList();
            Deliveries.AddRange(added);
            return Task.FromResult(added.Count);
        }

        public Task AddSubscriptionAsync(WebhookSubscription subscription, CancellationToken ct) { Subscriptions.Add(subscription); return Task.CompletedTask; }
        public Task<IReadOnlyList<WebhookSubscription>> ListSubscriptionsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<WebhookSubscription>>(Subscriptions);
        public Task<bool> DeactivateSubscriptionAsync(Guid id, CancellationToken ct) => Task.FromResult(false);
        public Task<IReadOnlyList<WebhookDelivery>> ListDeliveriesAsync(Guid subscriptionId, WebhookDeliveryStatus? status, CancellationToken ct) => Task.FromResult<IReadOnlyList<WebhookDelivery>>(Deliveries);
        public Task<bool> ReplayDeliveryAsync(Guid deliveryId, CancellationToken ct) => Task.FromResult(false);
    }

    private readonly FakeWebhookStore _store = new();
    private readonly WebhookFanOutHandler _handler;

    public WebhookFanOutHandlerTests()
    {
        _handler = new WebhookFanOutHandler(_store, new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56)), NullLogger<WebhookFanOutHandler>.Instance);
        _store.Subscriptions.Add(Subscription("ledger", "PaymentProcessed"));
        _store.Subscriptions.Add(Subscription("support", "PaymentProcessed,PaymentRejected"));
        var inactive = Subscription("old", "PaymentProcessed");
        inactive.IsActive = false;
        _store.Subscriptions.Add(inactive);
    }

    private static WebhookSubscription Subscription(string name, string types) => new()
    {
        Id = Guid.NewGuid(), Name = name, Url = $"https://{name}.example.com/hooks",
        Secret = WebhookSignature.GenerateSecret(), EventTypes = types
    };

    [Fact]
    public async Task An_event_is_queued_once_for_each_active_subscription_that_wants_it()
    {
        var processed = await _handler.HandleAsync(Guid.NewGuid(), "PaymentProcessed", """{"paymentId":"p1"}""", CancellationToken.None);
        var rejected = await _handler.HandleAsync(Guid.NewGuid(), "PaymentRejected", """{"requestId":"r1"}""", CancellationToken.None);

        Assert.Equal(2, processed);   // ledger and support, not the inactive one
        Assert.Equal(1, rejected);    // support only
    }

    [Fact]
    public async Task The_same_event_delivered_twice_is_queued_once()
    {
        var eventId = Guid.NewGuid();
        await _handler.HandleAsync(eventId, "PaymentProcessed", "{}", CancellationToken.None);
        var second = await _handler.HandleAsync(eventId, "PaymentProcessed", "{}", CancellationToken.None);

        Assert.Equal(0, second);
        Assert.Equal(2, _store.Deliveries.Count);
    }

    [Fact]
    public async Task The_payload_wraps_the_event_with_its_type()
    {
        await _handler.HandleAsync(Guid.NewGuid(), "PaymentRejected", """{"requestId":"r1","reason":"limit_exceeded"}""", CancellationToken.None);

        using var json = JsonDocument.Parse(_store.Deliveries.Single().Payload);
        Assert.Equal("PaymentRejected", json.RootElement.GetProperty("type").GetString());
        Assert.Equal("limit_exceeded", json.RootElement.GetProperty("data").GetProperty("reason").GetString());
    }
}
