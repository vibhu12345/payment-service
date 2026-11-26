namespace Payments.Domain.Exceptions;

/// <summary>Base class for business rule violations. The API maps these to 4xx responses.</summary>
public abstract class DomainException(string message) : Exception(message);

public sealed class InvalidPaymentException(string message) : DomainException(message);

public sealed class LimitExceededException(string customerId, decimal amount, decimal limit)
    : DomainException($"Amount {amount} exceeds the per-transaction limit of {limit} for customer {customerId}.")
{
    public string CustomerId { get; } = customerId;
    public decimal Amount { get; } = amount;
    public decimal Limit { get; } = limit;
}
