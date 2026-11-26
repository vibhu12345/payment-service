using Payments.Domain.Exceptions;

namespace Payments.Domain.Payments;

/// <summary>
/// A processed payment. It can only be created through <see cref="Create"/>,
/// so an invalid payment can never exist.
/// </summary>
public sealed class Payment
{
    public const int MaxRequestIdLength = 100;
    public const int MaxCustomerIdLength = 50;

    private Payment() { }   // for EF Core

    public Guid Id { get; private set; }

    /// <summary>The caller's idempotency key. Unique in the database.</summary>
    public string RequestId { get; private set; } = null!;

    /// <summary>SHA-256 of the request body, to detect the same key reused with a different body.</summary>
    public string RequestHash { get; private set; } = null!;

    public string CustomerId { get; private set; } = null!;
    public AccountType AccountType { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal Fee { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Payment Create(
        string requestId,
        string requestHash,
        string customerId,
        AccountType accountType,
        decimal amount,
        string currency,
        decimal fee,
        DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > MaxRequestIdLength)
            throw new InvalidPaymentException($"Request ID is required and must be at most {MaxRequestIdLength} characters.");
        if (string.IsNullOrWhiteSpace(customerId) || customerId.Length > MaxCustomerIdLength)
            throw new InvalidPaymentException($"Customer ID is required and must be at most {MaxCustomerIdLength} characters.");
        if (amount <= 0)
            throw new InvalidPaymentException("Amount must be greater than zero.");
        if (decimal.Round(amount, 2) != amount)
            throw new InvalidPaymentException("Amount can have at most two decimal places.");
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3)
            throw new InvalidPaymentException("Currency must be a three-letter ISO code.");
        if (fee < 0 || fee > amount)
            throw new InvalidPaymentException("Fee must be between zero and the amount.");

        return new Payment
        {
            Id = Guid.CreateVersion7(),          // time-ordered GUID: friendlier to clustered indexes
            RequestId = requestId,
            RequestHash = requestHash,
            CustomerId = customerId,
            AccountType = accountType,
            Amount = amount,
            Currency = currency.ToUpperInvariant(),
            Fee = fee,
            CreatedAt = createdAt
        };
    }
}
