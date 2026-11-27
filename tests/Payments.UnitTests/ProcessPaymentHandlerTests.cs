using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Payments.Application.Customers;
using Payments.Application.Diagnostics;
using Payments.Application.Exceptions;
using Payments.Application.Fees;
using Payments.Application.Payments;
using Payments.Domain.Exceptions;
using Payments.Domain.Payments;
using Payments.UnitTests.Fakes;

namespace Payments.UnitTests;

public sealed class ProcessPaymentHandlerTests : IDisposable
{
    private readonly InMemoryStore _store = new();
    private readonly FakePaymentRepository _payments;
    private readonly FakeOutbox _outbox = new();
    private readonly FakeUnitOfWork _unitOfWork;
    private readonly FakeCustomerProfileProvider _customers = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero));
    private readonly TestMeterFactory _meters = new();
    private readonly ProcessPaymentHandler _handler;

    public ProcessPaymentHandlerTests()
    {
        _payments = new FakePaymentRepository(_store);
        _unitOfWork = new FakeUnitOfWork(_store, _payments, _outbox);

        _customers.Customers["C-PREMIUM"] = new CustomerProfile("C-PREMIUM", AccountType.Premium, 100_000m);
        _customers.Customers["C-STANDARD"] = new CustomerProfile("C-STANDARD", AccountType.Standard, 25_000m);

        var fees = new FeeCalculator(Options.Create(new FeeOptions
        {
            Rates = { [AccountType.Standard] = 0.02m, [AccountType.Premium] = 0.01m }
        }));

        _handler = new ProcessPaymentHandler(
            _payments, _outbox, _unitOfWork, _customers, fees, _clock,
            new PaymentsMetrics(_meters), NullLogger<ProcessPaymentHandler>.Instance);
    }

    public void Dispose() => _meters.Dispose();

    private Task<PaymentResult> Pay(string requestId, string customerId, decimal amount, string currency = "INR") =>
        _handler.HandleAsync(new ProcessPaymentCommand(requestId, customerId, amount, currency), CancellationToken.None);

    [Fact]
    public async Task Charges_the_fee_for_the_customers_account_type()
    {
        var premium = await Pay("req-1", "C-PREMIUM", 1000m);
        var standard = await Pay("req-2", "C-STANDARD", 1000m);

        Assert.Equal(10m, premium.Fee);
        Assert.Equal(20m, standard.Fee);
        Assert.False(premium.IsReplay);
    }

    [Fact]
    public async Task Saves_the_payment_and_its_event_together()
    {
        var result = await Pay("req-1", "C-PREMIUM", 1000m);

        Assert.True(_store.Payments.ContainsKey("req-1"));
        var evt = Assert.IsType<PaymentProcessed>(Assert.Single(_store.PublishedEvents));
        Assert.Equal(result.PaymentId, evt.PaymentId);
        Assert.Equal(_clock.GetUtcNow(), evt.OccurredAt);
    }

    [Fact]
    public async Task A_repeated_request_returns_the_stored_result_without_charging_again()
    {
        var first = await Pay("req-1", "C-PREMIUM", 1000m);
        var second = await Pay("req-1", "C-PREMIUM", 1000m);

        Assert.True(second.IsReplay);
        Assert.Equal(first.PaymentId, second.PaymentId);
        Assert.Equal(first.Fee, second.Fee);
        Assert.Single(_store.Payments);
        Assert.Single(_store.PublishedEvents);
        Assert.Equal(1, _unitOfWork.Commits);
    }

    [Fact]
    public async Task The_same_key_with_a_different_body_is_a_conflict()
    {
        await Pay("req-1", "C-PREMIUM", 1000m);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => Pay("req-1", "C-PREMIUM", 2000m));
    }

    [Fact]
    public async Task Over_the_limit_is_rejected_and_nothing_is_saved()
    {
        var error = await Assert.ThrowsAsync<LimitExceededException>(() => Pay("req-1", "C-STANDARD", 30_000m));

        Assert.Equal(25_000m, error.Limit);
        Assert.Empty(_store.Payments);
        Assert.Empty(_store.PublishedEvents);
    }

    [Fact]
    public async Task A_rejected_request_can_be_retried_with_the_same_key_after_the_problem_is_fixed()
    {
        // The old code marked the request as processed before the limit check, so a retry returned 0.
        await Assert.ThrowsAsync<LimitExceededException>(() => Pay("req-1", "C-STANDARD", 30_000m));
        _customers.Customers["C-STANDARD"] = new CustomerProfile("C-STANDARD", AccountType.Standard, 50_000m);

        var retry = await Pay("req-1", "C-STANDARD", 30_000m);

        Assert.False(retry.IsReplay);
        Assert.Equal(600m, retry.Fee);
    }

    [Fact]
    public async Task An_unknown_customer_is_rejected() =>
        await Assert.ThrowsAsync<CustomerNotFoundException>(() => Pay("req-1", "C-NOBODY", 100m));

    [Fact]
    public async Task If_the_unique_index_still_fires_the_stored_payment_is_returned()
    {
        // Final guard. Simulate a payment with the same ID being saved just before our commit,
        // for example by a request that took over an expired idempotency claim.
        var hash = RequestHasher.Compute(new ProcessPaymentCommand("req-1", "C-PREMIUM", 1000m, "INR"));
        var competitor = Payment.Create("req-1", hash, "C-PREMIUM", AccountType.Premium, 1000m, "INR", 10m, _clock.GetUtcNow());
        _unitOfWork.BeforeCommit = () =>
        {
            _store.Payments["req-1"] = competitor;
            _unitOfWork.BeforeCommit = null;
        };

        var result = await Pay("req-1", "C-PREMIUM", 1000m);

        Assert.True(result.IsReplay);
        Assert.Equal(competitor.Id, result.PaymentId);
        Assert.Single(_store.Payments);
    }

    public static TheoryData<string, string, decimal, string> InvalidRequests => new()
    {
        { "", "C-PREMIUM", 100m, "INR" },       // missing Idempotency-Key
        { "req-1", "", 100m, "INR" },           // missing customer
        { "req-1", "C-PREMIUM", 0m, "INR" },    // zero amount
        { "req-1", "C-PREMIUM", 10.123m, "INR" },  // three decimals
        { "req-1", "C-PREMIUM", 100m, "RUPEES" }   // not an ISO code
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_requests_are_rejected_before_any_work(string requestId, string customerId, decimal amount, string currency)
    {
        await Assert.ThrowsAsync<RequestValidationException>(() => Pay(requestId, customerId, amount, currency));
        Assert.Empty(_store.Payments);
    }
}
