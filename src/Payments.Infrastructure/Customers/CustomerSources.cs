using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Payments.Application.Customers;
using Payments.Domain.Payments;

namespace Payments.Infrastructure.Customers;

/// <summary>Where customer profiles come from, before caching.</summary>
internal interface ICustomerProfileSource
{
    Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct);
}

/// <summary>
/// Calls the Customer service. Registered as a typed HttpClient from IHttpClientFactory,
/// with the standard resilience handler (timeouts, retries, circuit breaker).
/// </summary>
internal sealed class CustomerProfileApiClient(HttpClient http) : ICustomerProfileSource
{
    public async Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"customers/{Uri.EscapeDataString(customerId)}/payment-profile", ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<CustomerProfileDto>(ct)
            ?? throw new InvalidOperationException("The Customer service returned an empty profile.");

        return new CustomerProfile(customerId, dto.AccountType, dto.PerTransactionLimit);
    }

    private sealed record CustomerProfileDto(AccountType AccountType, decimal PerTransactionLimit);
}

public sealed class LocalCustomersOptions
{
    public const string SectionName = "LocalCustomers";
    public Dictionary<string, LocalCustomer> Customers { get; init; } = new();
}

public sealed class LocalCustomer
{
    public AccountType AccountType { get; init; }
    public decimal PerTransactionLimit { get; init; }
}

/// <summary>For local runs and tests, when no Customer service URL is configured.</summary>
internal sealed class ConfigurationCustomerProfileSource(IOptionsMonitor<LocalCustomersOptions> options) : ICustomerProfileSource
{
    public Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct) =>
        Task.FromResult(options.CurrentValue.Customers.TryGetValue(customerId, out var customer)
            ? new CustomerProfile(customerId, customer.AccountType, customer.PerTransactionLimit)
            : null);
}
