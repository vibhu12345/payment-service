using System.Diagnostics.Metrics;
using Payments.Application.Abstractions;
using Payments.Application.Customers;
using Payments.Application.Exceptions;
using Payments.Domain.Payments;

namespace Payments.UnitTests.Fakes;

/// <summary>
/// An in-memory "database": the repository, outbox and unit of work share it,
/// so a save commits the payment and its events together, like the real transaction.
/// </summary>
internal sealed class InMemoryStore
{
    public Dictionary<string, Payment> Payments { get; } = new();
    public List<object> PublishedEvents { get; } = [];
    public Dictionary<(string Consumer, string MessageId), InboxRecord> Inbox { get; } = new();
}

internal sealed class FakePaymentRepository(InMemoryStore store) : IPaymentRepository
{
    public List<Payment> Pending { get; } = [];

    public Task<Payment?> GetByRequestIdAsync(string requestId, CancellationToken ct) =>
        Task.FromResult(store.Payments.GetValueOrDefault(requestId));

    public void Add(Payment payment) => Pending.Add(payment);
}

internal sealed class FakeOutbox : IOutbox
{
    public List<object> Pending { get; } = [];
    public void Enqueue<TEvent>(TEvent integrationEvent) where TEvent : class => Pending.Add(integrationEvent);
}

/// <summary>Inbox records staged until the unit of work commits, like the EF Core change tracker.</summary>
internal sealed class FakeInbox(InMemoryStore store) : IInbox
{
    public Dictionary<(string Consumer, string MessageId), InboxRecord> Pending { get; } = new();

    public Task<InboxRecord?> FindAsync(string consumer, string messageId, CancellationToken ct) =>
        Task.FromResult(store.Inbox.GetValueOrDefault((consumer, messageId)));

    public void MarkHandled(string consumer, string messageId, string requestHash, string outcome) =>
        Pending[(consumer, messageId)] = new InboxRecord(requestHash, outcome);
}

internal sealed class FakeUnitOfWork(
    InMemoryStore store, FakePaymentRepository payments, FakeOutbox outbox, FakeInbox? inbox = null) : IUnitOfWork
{
    /// <summary>Runs just before the commit: lets a test insert a competing write (a race) or fail the save.</summary>
    public Action? BeforeCommit { get; set; }

    public int Commits { get; private set; }

    public Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            BeforeCommit?.Invoke();
        }
        catch
        {
            Discard();   // the database failed: the transaction rolls back
            throw;
        }

        if (payments.Pending.Any(p => store.Payments.ContainsKey(p.RequestId)) ||
            (inbox?.Pending.Keys.Any(store.Inbox.ContainsKey) ?? false))
        {
            Discard();   // nothing in a failed transaction is kept
            throw new DuplicateRequestException(new InvalidOperationException("unique index violation"));
        }

        foreach (var payment in payments.Pending)
            store.Payments[payment.RequestId] = payment;
        store.PublishedEvents.AddRange(outbox.Pending);
        if (inbox is not null)
            foreach (var (key, record) in inbox.Pending)
                store.Inbox[key] = record;

        Discard();
        Commits++;
        return Task.CompletedTask;
    }

    private void Discard()
    {
        payments.Pending.Clear();
        outbox.Pending.Clear();
        inbox?.Pending.Clear();
    }
}

internal sealed class FakeCustomerProfileProvider : ICustomerProfileProvider
{
    public Dictionary<string, CustomerProfile> Customers { get; } = new();

    public Task<CustomerProfile?> GetAsync(string customerId, CancellationToken ct) =>
        Task.FromResult(Customers.GetValueOrDefault(customerId));
}

internal sealed class TestMeterFactory : IMeterFactory
{
    private readonly List<Meter> _meters = [];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(options);
        _meters.Add(meter);
        return meter;
    }

    public void Dispose() => _meters.ForEach(m => m.Dispose());
}
