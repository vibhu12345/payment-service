using Payments.Infrastructure.Outbox;

namespace Payments.Infrastructure.Messaging;

internal interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct);
}
