using Payments.Domain.Fees;
using Payments.Domain.Payments;

namespace Payments.UnitTests;

public class PercentageFeePolicyTests
{
    public static TheoryData<decimal, decimal, decimal> FeeCases => new()
    {
        { 1000m, 0.01m, 10.00m },
        { 1000m, 0.02m, 20.00m },
        { 0.25m, 0.02m, 0.00m },     // 0.005 rounds to the even 0.00
        { 0.75m, 0.02m, 0.02m },     // 0.015 rounds to the even 0.02
        { 123.45m, 0.02m, 2.47m }    // 2.469 rounds to 2.47
    };

    [Theory]
    [MemberData(nameof(FeeCases))]
    public void Calculates_and_rounds_to_two_decimals(decimal amount, decimal rate, decimal expected)
    {
        var policy = new PercentageFeePolicy(AccountType.Standard, rate);

        Assert.Equal(expected, policy.CalculateFee(amount));
    }

    public static TheoryData<decimal> InvalidRates => new() { -0.01m, 1.01m };

    [Theory]
    [MemberData(nameof(InvalidRates))]
    public void Rejects_a_rate_outside_zero_to_one(decimal rate) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PercentageFeePolicy(AccountType.Premium, rate));
}
