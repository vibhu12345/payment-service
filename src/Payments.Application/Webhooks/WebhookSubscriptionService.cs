using Microsoft.Extensions.Options;
using Payments.Application.Exceptions;

namespace Payments.Application.Webhooks;

/// <summary>Registers and manages partners' webhook endpoints.</summary>
public sealed class WebhookSubscriptionService(IWebhookStore store, IOptions<WebhookOptions> options, TimeProvider clock)
{
    public async Task<WebhookSubscription> CreateAsync(string name, string url, IReadOnlyList<string> eventTypes, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
            errors["name"] = ["A name of at most 100 characters is required."];
        if (WebhookUrlRules.Validate(url ?? "", options.Value) is { } urlError)
            errors["url"] = [urlError];
        var unknown = (eventTypes ?? []).Except(WebhookOptions.KnownEventTypes, StringComparer.Ordinal).ToList();
        if (eventTypes is null || eventTypes.Count == 0 || unknown.Count > 0)
            errors["eventTypes"] = [$"Choose one or more of: {string.Join(", ", WebhookOptions.KnownEventTypes)}."];
        if (errors.Count > 0)
            throw new RequestValidationException(errors);

        var subscription = new WebhookSubscription
        {
            Id = Guid.CreateVersion7(),
            Name = name.Trim(),
            Url = url!,
            Secret = WebhookSignature.GenerateSecret(),
            EventTypes = string.Join(',', eventTypes!.Distinct()),
            CreatedAt = clock.GetUtcNow()
        };
        await store.AddSubscriptionAsync(subscription, ct);
        return subscription;
    }

    public Task<IReadOnlyList<WebhookSubscription>> ListAsync(CancellationToken ct) => store.ListSubscriptionsAsync(ct);
    public Task<bool> DeactivateAsync(Guid id, CancellationToken ct) => store.DeactivateSubscriptionAsync(id, ct);

    public Task<IReadOnlyList<WebhookDelivery>> DeliveriesAsync(Guid subscriptionId, WebhookDeliveryStatus? status, CancellationToken ct) =>
        store.ListDeliveriesAsync(subscriptionId, status, ct);

    public Task<bool> ReplayAsync(Guid deliveryId, CancellationToken ct) => store.ReplayDeliveryAsync(deliveryId, ct);
}
