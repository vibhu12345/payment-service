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

internal sealed class FakeUnitOfWork(InMemoryStore store, FakePaymentRepository payments, FakeOutbox outbox) : IUnitOfWork
{
    /// <summary>Runs just before the commit: lets a test insert a competing payment (a race).</summary>
    public Action? BeforeCommit { get; set; }

    public int Commits { get; private set; }

    public Task SaveChangesAsync(CancellationToken ct)
    {
        BeforeCommit?.Invoke();

        if (payments.Pending.Any(p => store.Payments.ContainsKey(p.RequestId)))
        {
            payments.Pending.Clear();
            outbox.Pending.Clear();
            throw new DuplicateRequestException(new InvalidOperationException("unique index violation"));
        }

        foreach (var payment in payments.Pending)
            store.Payments[payment.RequestId] = payment;
        store.PublishedEvents.AddRange(outbox.Pending);

        payments.Pending.Clear();
        outbox.Pending.Clear();
        Commits++;
        return Task.CompletedTask;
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
