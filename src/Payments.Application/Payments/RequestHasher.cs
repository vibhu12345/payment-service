using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Payments.Application.Payments;

/// <summary>
/// Fingerprint of the request body. If a client reuses an idempotency key with a different body,
/// the hashes differ and the request is rejected instead of silently returning the old result.
/// </summary>
internal static class RequestHasher
{
    public static string Compute(ProcessPaymentCommand command)
    {
        // Null-safe: the queue path hashes a command before it is validated
        var canonical = string.Join('|',
            command.CustomerId?.Trim() ?? "",
            command.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            command.Currency?.Trim().ToUpperInvariant() ?? "");

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
