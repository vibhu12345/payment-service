using System.Text;
using Payments.Application.Webhooks;

namespace Payments.Infrastructure.Webhooks;

internal sealed record WebhookSendResult(bool Success, int? StatusCode, string? Error);

/// <summary>Sends one signed delivery to a partner's endpoint.</summary>
internal sealed class WebhookSender(IHttpClientFactory httpClientFactory, TimeProvider clock)
{
    public const string ClientName = "webhooks";

    public async Task<WebhookSendResult> SendAsync(WebhookSubscription subscription, WebhookDelivery delivery, CancellationToken ct)
    {
        var id = delivery.EventId.ToString();   // the same on every retry, so the partner can drop duplicates
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds();

        using var request = new HttpRequestMessage(HttpMethod.Post, subscription.Url)
        {
            Content = new StringContent(delivery.Payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("webhook-id", id);
        request.Headers.Add("webhook-timestamp", timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("webhook-signature", WebhookSignature.Sign(subscription.Secret, id, timestamp, delivery.Payload));

        try
        {
            using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, ct);
            var status = (int)response.StatusCode;
            return response.IsSuccessStatusCode
                ? new WebhookSendResult(true, status, null)
                : new WebhookSendResult(false, status, $"The endpoint answered {status}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new WebhookSendResult(false, null, ex.Message);   // timeout, refused address, network error
        }
    }
}
