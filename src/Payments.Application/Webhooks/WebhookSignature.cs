using System.Security.Cryptography;
using System.Text;

namespace Payments.Application.Webhooks;

/// <summary>
/// Signs webhook requests the way the Standard Webhooks spec (standardwebhooks.com) describes,
/// so partners can verify them with off-the-shelf libraries:
/// <list type="bullet">
/// <item>Headers: webhook-id, webhook-timestamp (Unix seconds), webhook-signature.</item>
/// <item>Signed content: "{id}.{timestamp}.{body}", HMAC-SHA256 with the secret key.</item>
/// <item>Signature header: "v1," + base64 of the HMAC.</item>
/// </list>
/// The timestamp lets receivers reject old requests that an attacker replays.
/// </summary>
public static class WebhookSignature
{
    private const string SecretPrefix = "whsec_";

    public static string GenerateSecret() =>
        SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Sign(string secret, string id, long timestamp, string body)
    {
        var key = Convert.FromBase64String(secret.StartsWith(SecretPrefix, StringComparison.Ordinal) ? secret[SecretPrefix.Length..] : secret);
        var signed = Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}");
        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, signed));
    }

    /// <summary>What a receiver does: recompute the signature and compare in constant time.</summary>
    public static bool Verify(string secret, string id, long timestamp, string body, string signatureHeader)
    {
        var expected = Encoding.ASCII.GetBytes(Sign(secret, id, timestamp, body));
        // The header may hold several space-separated signatures, during secret rotation
        return signatureHeader.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(candidate => CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(candidate)));
    }
}
