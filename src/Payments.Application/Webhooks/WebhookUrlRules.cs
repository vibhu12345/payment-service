using System.Net;
using System.Net.Sockets;

namespace Payments.Application.Webhooks;

/// <summary>
/// Protects against SSRF (server-side request forgery: tricking our server into calling an internal address,
/// such as the cloud metadata endpoint 169.254.169.254 or an internal admin API).
/// URLs are checked when registered, and every address is checked again just before connecting,
/// because a public host name can later be pointed at a private address.
/// </summary>
public static class WebhookUrlRules
{
    /// <returns>A reason the URL is not allowed, or null if it is fine.</returns>
    public static string? Validate(string url, WebhookOptions options)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return "The URL must be absolute.";
        if (uri.Scheme != Uri.UriSchemeHttps && !(options.AllowHttp && uri.Scheme == Uri.UriSchemeHttp))
            return "The URL must use https.";
        if (!string.IsNullOrEmpty(uri.UserInfo))
            return "The URL must not contain a user name or password.";
        if (!options.AllowPrivateNetworks)
        {
            if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return "The URL must not point to this machine.";
            if (IPAddress.TryParse(uri.Host, out var ip) && IsBlocked(ip))
                return "The URL must not point to a private or internal address.";
        }
        return null;
    }

    /// <summary>Loopback, private, link-local, carrier-grade NAT, unspecified and unique-local addresses.</summary>
    public static bool IsBlocked(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return true;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10                                   // 10.0.0.0/8
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)    // 172.16.0.0/12
                || (b[0] == 192 && b[1] == 168)                 // 192.168.0.0/16
                || (b[0] == 169 && b[1] == 254)                 // 169.254.0.0/16: link-local, cloud metadata
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // 100.64.0.0/10: carrier-grade NAT
                || b[0] == 0;                                   // 0.0.0.0/8
        }

        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
    }
}
