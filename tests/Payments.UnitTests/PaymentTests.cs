using Payments.Domain.Exceptions;
using Payments.Domain.Payments;

namespace Payments.UnitTests;

public class PaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Creates_a_valid_payment_with_upper_case_currency()
    {
        var payment = Payment.Create("req-1", "HASH", "C-1", AccountType.Premium, 100m, "inr", 1m, Now);

        Assert.Equal("INR", payment.Currency);
        Assert.NotEqual(Guid.Empty, payment.Id);
    }

    public static TheoryData<decimal> InvalidAmounts => new() { 0m, -5m, 10.001m };

    [Theory]
    [MemberData(nameof(InvalidAmounts))]
    public void Rejects_an_invalid_amount(decimal amount) =>
        Assert.Throws<InvalidPaymentException>(() =>
            Payment.Create("req-1", "HASH", "C-1", AccountType.Standard, amount, "INR", 0m, Now));

    [Fact]
    public void Rejects_a_fee_larger_than_the_amount() =>
        Assert.Throws<InvalidPaymentException>(() =>
            Payment.Create("req-1", "HASH", "C-1", AccountType.Standard, 10m, "INR", 11m, Now));
}
