using System.Text.Json;
using Payments.Application.Abstractions;
using Payments.Infrastructure.Outbox;

namespace Payments.Infrastructure.Persistence;

internal sealed class EfOutbox(PaymentsDbContext db, TimeProvider clock) : IOutbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Enqueue<TEvent>(TEvent integrationEvent) where TEvent : class =>
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Type = typeof(TEvent).Name,
            Payload = JsonSerializer.Serialize(integrationEvent, Json),
            OccurredAt = clock.GetUtcNow()
        });
}
