using Microsoft.Extensions.Caching.Hybrid;
using Payments.Application.Customers;

namespace Payments.Infrastructure.Customers;

/// <summary>
/// Caches customer profiles through Microsoft's <see cref="HybridCache"/> interface. FusionCache is the
/// implementation (see AddCaching): in memory on each instance, plus Redis and a backplane when configured.
/// The expiry, fail-safe and timeouts come from the default entry options set there, so they are in one place.
/// For an immediate change, the Customer service can publish an event and this service can call
/// <c>cache.RemoveAsync(key)</c> or <c>cache.RemoveByTagAsync("customer-profiles")</c>; the backplane
/// then tells every other instance to drop its in-memory copy.
/// </summary>
internal sealed class CachedCustomerProfileProvider(HybridCache cache, ICustomerProfileSource source) : ICustomerProfileProvider
{
    private static readonly string[] Tags = ["customer-profiles"];

    public async Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct) =>
        await cache.GetOrCreateAsync<CustomerProfile?>(
            $"customer-profile:{customerId}",
            async token => await source.GetAsync(customerId, token),   // runs once per key, even under load
            options: null,                                              // the defaults: 5 minutes, fail-safe, timeouts
            tags: Tags,
            cancellationToken: ct);
}
