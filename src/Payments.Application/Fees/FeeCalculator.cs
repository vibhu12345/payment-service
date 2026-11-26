using Microsoft.Extensions.Options;
using Payments.Domain.Fees;
using Payments.Domain.Payments;

namespace Payments.Application.Fees;

/// <summary>Picks the fee policy for an account type.</summary>
public sealed class FeeCalculator
{
    private readonly Dictionary<AccountType, IFeePolicy> _policies;

    public FeeCalculator(IOptions<FeeOptions> options)
    {
        _policies = options.Value.Rates.ToDictionary(
            rate => rate.Key,
            rate => (IFeePolicy)new PercentageFeePolicy(rate.Key, rate.Value));
    }

    public decimal Calculate(AccountType accountType, decimal amount) =>
        _policies.TryGetValue(accountType, out var policy)
            ? policy.CalculateFee(amount)
            : throw new InvalidOperationException($"No fee policy is configured for account type {accountType}.");
}
