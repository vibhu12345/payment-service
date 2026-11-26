using Microsoft.Extensions.Logging;
using Payments.Infrastructure.Outbox;

namespace Payments.Infrastructure.Messaging;

/// <summary>Used when no Service Bus is configured (local runs). Logs events instead of sending them.</summary>
internal sealed class LoggingEventPublisher(ILogger<LoggingEventPublisher> logger) : IEventPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        logger.LogInformation("Event {EventType} {MessageId} (no Service Bus configured): {Payload}",
            message.Type, message.Id, message.Payload);
        return Task.CompletedTask;
    }
}
