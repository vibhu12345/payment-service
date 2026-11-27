using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Payments.Application.Customers;
using Payments.Application.Diagnostics;
using Payments.Application.Fees;
using Payments.Application.Payments;
using Payments.Domain.Payments;
using Payments.UnitTests.Fakes;

namespace Payments.UnitTests;

/// <summary>The queue entry point: same rules as the API, but outcomes become events instead of HTTP responses.</summary>
public sealed class ProcessPaymentMessageHandlerTests : IDisposable
{
    private readonly InMemoryStore _store = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
    private readonly TestMeterFactory _meters = new();
    private readonly FakeIdempotencyStore _keys;
    private readonly ProcessPaymentMessageHandler _handler;

    public ProcessPaymentMessageHandlerTests()
    {
        var payments = new FakePaymentRepository(_store);
        var outbox = new FakeOutbox();
        var unitOfWork = new FakeUnitOfWork(_store, payments, outbox);
        var customers = new FakeCustomerProfileProvider();
        customers.Customers["C-STANDARD"] = new CustomerProfile("C-STANDARD", AccountType.Standard, 25_000m);

        var fees = new FeeCalculator(Options.Create(new FeeOptions
        {
            Rates = { [AccountType.Standard] = 0.02m, [AccountType.Premium] = 0.01m }
        }));
        var paymentHandler = new ProcessPaymentHandler(payments, outbox, unitOfWork, customers, fees, _clock,
            new PaymentsMetrics(_meters), NullLogger<ProcessPaymentHandler>.Instance);

        _keys = new FakeIdempotencyStore(_clock);
        _handler = new ProcessPaymentMessageHandler(paymentHandler, _keys, outbox, unitOfWork, _clock,
            NullLogger<ProcessPaymentMessageHandler>.Instance);
    }

    public void Dispose() => _meters.Dispose();

    private Task<MessageOutcome> Handle(string messageId, string customerId, decimal amount) =>
        _handler.HandleAsync(new ProcessPaymentCommand(messageId, customerId, amount, "INR"), CancellationToken.None);

    [Fact]
    public async Task A_valid_command_is_processed_and_publishes_PaymentProcessed()
    {
        var outcome = await Handle("msg-1", "C-STANDARD", 1000m);

        Assert.Equal(MessageOutcome.Processed, outcome);
        Assert.IsType<PaymentProcessed>(Assert.Single(_store.PublishedEvents));
    }

    [Fact]
    public async Task A_redelivered_message_does_not_charge_again()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);

        var outcome = await Handle("msg-1", "C-STANDARD", 1000m);   // Service Bus delivered it again

        Assert.Equal(MessageOutcome.Duplicate, outcome);
        Assert.Single(_store.Payments);
        Assert.Single(_store.PublishedEvents);   // no second PaymentProcessed
    }

    [Fact]
    public async Task Over_the_limit_publishes_PaymentRejected_instead_of_failing()
    {
        var outcome = await Handle("msg-1", "C-STANDARD", 30_000m);

        Assert.Equal(MessageOutcome.Rejected, outcome);
        Assert.Empty(_store.Payments);
        var rejected = Assert.IsType<PaymentRejected>(Assert.Single(_store.PublishedEvents));
        Assert.Equal("limit_exceeded", rejected.Reason);
        Assert.Equal("msg-1", rejected.RequestId);
    }

    [Fact]
    public async Task An_unknown_customer_publishes_PaymentRejected()
    {
        var outcome = await Handle("msg-1", "C-NOBODY", 100m);

        Assert.Equal(MessageOutcome.Rejected, outcome);
        Assert.Equal("customer_not_found", Assert.IsType<PaymentRejected>(Assert.Single(_store.PublishedEvents)).Reason);
    }

    [Fact]
    public async Task An_invalid_command_publishes_PaymentRejected()
    {
        var outcome = await Handle("msg-1", "C-STANDARD", -5m);

        Assert.Equal(MessageOutcome.Rejected, outcome);
        Assert.Equal("invalid_request", Assert.IsType<PaymentRejected>(Assert.Single(_store.PublishedEvents)).Reason);
    }

    [Fact]
    public async Task A_redelivered_rejected_command_publishes_PaymentRejected_only_once()
    {
        await Handle("msg-1", "C-STANDARD", 30_000m);

        var outcome = await Handle("msg-1", "C-STANDARD", 30_000m);   // delivered again

        Assert.Equal(MessageOutcome.Duplicate, outcome);
        Assert.Single(_store.PublishedEvents);
    }

    [Fact]
    public async Task A_command_still_being_handled_by_another_delivery_is_left_for_later()
    {
        var command = new ProcessPaymentCommand("msg-1", "C-STANDARD", 1000m, "INR");
        _keys.HoldByAnotherDelivery(ProcessPaymentMessageHandler.Scope, "msg-1", "any");

        var outcome = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.Equal(MessageOutcome.InProgress, outcome);
        Assert.Empty(_store.Payments);
        Assert.Empty(_store.PublishedEvents);
    }

    [Fact]
    public async Task The_same_id_with_a_different_command_is_rejected_without_touching_the_original()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);

        var outcome = await Handle("msg-1", "C-STANDARD", 2000m);

        Assert.Equal(MessageOutcome.Rejected, outcome);
        Assert.Single(_store.Payments);
        Assert.Equal("request_id_reused", Assert.IsType<PaymentRejected>(_store.PublishedEvents.Last()).Reason);
        Assert.True(_keys.IsCompleted(ProcessPaymentMessageHandler.Scope, "msg-1"));
    }

    [Fact]
    public async Task Every_handled_command_is_marked_completed()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);    // processed
        await Handle("msg-2", "C-STANDARD", 30_000m);  // rejected

        Assert.True(_keys.IsCompleted(ProcessPaymentMessageHandler.Scope, "msg-1"));
        Assert.True(_keys.IsCompleted(ProcessPaymentMessageHandler.Scope, "msg-2"));
    }
}
