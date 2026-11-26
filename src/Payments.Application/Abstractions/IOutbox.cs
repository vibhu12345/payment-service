namespace Payments.Application.Abstractions;

/// <summary>
/// Queues an integration event to be saved in the same transaction as the business data.
/// A background processor publishes it later (transactional outbox pattern).
/// </summary>
public interface IOutbox
{
    void Enqueue<TEvent>(TEvent integrationEvent) where TEvent : class;
}
