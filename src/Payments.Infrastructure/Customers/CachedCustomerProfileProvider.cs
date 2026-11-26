using Microsoft.Extensions.Caching.Hybrid;
using Payments.Application.Customers;

namespace Payments.Infrastructure.Customers;

/// <summary>
/// Caches customer profiles with HybridCache: in memory on each server, plus Redis when configured.
/// Entries expire, so a changed limit is picked up within minutes.
/// For an immediate change, the Customer service can publish an event and this service
/// can call <c>cache.RemoveByTagAsync("customer-profiles")</c> or remove the one key.
/// </summary>
internal sealed class CachedCustomerProfileProvider(HybridCache cache, ICustomerProfileSource source) : ICustomerProfileProvider
{
    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(1)
    };

    private static readonly string[] Tags = ["customer-profiles"];

    public async Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct) =>
        await cache.GetOrCreateAsync<CustomerProfile?>(
            $"customer-profile:{customerId}",
            async token => await source.GetAsync(customerId, token),
            EntryOptions,
            Tags,
            ct);
}
