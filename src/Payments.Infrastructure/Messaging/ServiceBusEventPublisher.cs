using Azure.Messaging.ServiceBus;
using Payments.Infrastructure.Outbox;

namespace Payments.Infrastructure.Messaging;

internal sealed class ServiceBusEventPublisher(ServiceBusSender sender) : IEventPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        var busMessage = new ServiceBusMessage(BinaryData.FromString(message.Payload))
        {
            // The same ID on every retry, so Service Bus duplicate detection and
            // consumers' inbox tables can drop repeats.
            MessageId = message.Id.ToString(),
            Subject = message.Type,
            ContentType = "application/json"
        };
        busMessage.ApplicationProperties["eventType"] = message.Type;
        busMessage.ApplicationProperties["occurredAt"] = message.OccurredAt.ToString("O");

        return sender.SendMessageAsync(busMessage, ct);
    }
}
