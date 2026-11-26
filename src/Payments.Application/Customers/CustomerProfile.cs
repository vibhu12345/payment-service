using Payments.Domain.Payments;

namespace Payments.Application.Customers;

/// <summary>
/// What payments need to know about a customer. The account type comes from here,
/// not from the request, so a caller cannot claim "Premium" to pay a lower fee.
/// </summary>
public sealed record CustomerProfile(string CustomerId, AccountType AccountType, decimal PerTransactionLimit);

public interface ICustomerProfileProvider
{
    /// <returns>The profile, or null when the customer does not exist.</returns>
    Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct);
}
