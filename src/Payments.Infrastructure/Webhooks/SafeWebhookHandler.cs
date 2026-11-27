using System.Net;
using System.Net.Sockets;
using Payments.Application.Webhooks;

namespace Payments.Infrastructure.Webhooks;

/// <summary>
/// The HTTP handler for webhook calls. It checks every address just before connecting, so a partner's host name
/// that is later pointed at an internal address (DNS rebinding) is still refused. Redirects are not followed,
/// because a redirect could also lead to an internal address.
/// </summary>
internal static class SafeWebhookHandler
{
    public static SocketsHttpHandler Create(WebhookOptions options) => new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var allowed = options.AllowPrivateNetworks ? addresses : addresses.Where(a => !WebhookUrlRules.IsBlocked(a)).ToArray();
            if (allowed.Length == 0)
                throw new HttpRequestException($"Refusing to connect to {context.DnsEndPoint.Host}: it resolves to a private or internal address.");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };
}
