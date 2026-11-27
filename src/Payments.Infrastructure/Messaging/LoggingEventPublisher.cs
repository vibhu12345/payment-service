using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payments.Application.Webhooks;
using Payments.Infrastructure.Outbox;

namespace Payments.Infrastructure.Messaging;

/// <summary>
/// Used when no Service Bus is configured (local runs). Logs events instead of sending them and,
/// when webhooks are on, hands them straight to the webhook fan-out, so webhooks can be tried locally.
/// </summary>
internal sealed class LoggingEventPublisher(
    ILogger<LoggingEventPublisher> logger,
    IServiceScopeFactory scopeFactory,
    IOptions<WebhookOptions> webhookOptions) : IEventPublisher
{
    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        logger.LogInformation("Event {EventType} {MessageId} (no Service Bus configured): {Payload}",
            message.Type, message.Id, message.Payload);

        if (!webhookOptions.Value.Enabled)
            return;

        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WebhookFanOutHandler>()
            .HandleAsync(message.Id, message.Type, message.Payload, ct);
    }
}
