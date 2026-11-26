using Payments.Domain.Payments;

namespace Payments.Domain.Fees;

/// <summary>A fee that is a percentage of the amount, rounded to two decimals.</summary>
public sealed class PercentageFeePolicy : IFeePolicy
{
    private readonly decimal _rate;

    public PercentageFeePolicy(AccountType accountType, decimal rate)
    {
        if (rate is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "Rate must be between 0 and 1.");

        AccountType = accountType;
        _rate = rate;
    }

    public AccountType AccountType { get; }

    // Banker's rounding (ToEven) avoids a systematic upward bias across many payments.
    // Agree the rounding rule with finance: some products require AwayFromZero.
    public decimal CalculateFee(decimal amount) =>
        Math.Round(amount * _rate, 2, MidpointRounding.ToEven);
}
