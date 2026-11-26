using Payments.Domain.Payments;

namespace Payments.Application.Fees;

/// <summary>Fee rates per account type, from configuration ("Fees:Rates").</summary>
public sealed class FeeOptions
{
    public const string SectionName = "Fees";

    public Dictionary<AccountType, decimal> Rates { get; init; } = new();
}
