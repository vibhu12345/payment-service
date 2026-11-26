using Payments.Domain.Payments;

namespace Payments.Domain.Fees;

/// <summary>
/// Strategy: one fee rule per account type. Adding an account type means adding a policy,
/// not editing an if/else in the payment code (open/closed principle).
/// </summary>
public interface IFeePolicy
{
    AccountType AccountType { get; }
    decimal CalculateFee(decimal amount);
}
