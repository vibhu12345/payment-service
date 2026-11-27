using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Payments.Api.Messaging;
using Payments.Application.Customers;
using Payments.Application.Diagnostics;
using Payments.Application.Fees;
using Payments.Application.Payments;
using Payments.Domain.Payments;
using Payments.UnitTests.Fakes;

namespace Payments.UnitTests;

/// <summary>
/// The queue entry point: same rules as the API, but outcomes become events instead of HTTP responses,
/// and duplicates are stopped by an inbox record that commits with the work.
/// </summary>
public sealed class ProcessPaymentMessageHandlerTests : IDisposable
{
    private readonly InMemoryStore _store = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
    private readonly TestMeterFactory _meters = new();
    private readonly FakeUnitOfWork _unitOfWork;
    private readonly ProcessPaymentMessageHandler _handler;

    public ProcessPaymentMessageHandlerTests()
    {
        var payments = new FakePaymentRepository(_store);
        var outbox = new FakeOutbox();
        var inbox = new FakeInbox(_store);
        _unitOfWork = new FakeUnitOfWork(_store, payments, outbox, inbox);
        var customers = new FakeCustomerProfileProvider();
        customers.Customers["C-STANDARD"] = new CustomerProfile("C-STANDARD", AccountType.Standard, 25_000m);

        var fees = new FeeCalculator(Options.Create(new FeeOptions
        {
            Rates = { [AccountType.Standard] = 0.02m, [AccountType.Premium] = 0.01m }
        }));
        var paymentHandler = new ProcessPaymentHandler(payments, outbox, _unitOfWork, customers, fees, _clock,
            new PaymentsMetrics(_meters), NullLogger<ProcessPaymentHandler>.Instance);

        _handler = new ProcessPaymentMessageHandler(paymentHandler, inbox, outbox, _unitOfWork, _clock,
            NullLogger<ProcessPaymentMessageHandler>.Instance);
    }

    public void Dispose() => _meters.Dispose();

    private static ProcessPaymentCommand Command(string messageId, string customerId, decimal amount) =>
        new(messageId, customerId, amount, "INR");

    private Task<MessageOutcome> Handle(string messageId, string customerId, decimal amount) =>
        _handler.HandleAsync(Command(messageId, customerId, amount), CancellationToken.None);

    private bool IsHandled(string messageId) =>
        _store.Inbox.ContainsKey((ProcessPaymentMessageHandler.Consumer, messageId));

    [Fact]
    public async Task A_valid_command_is_processed_and_publishes_PaymentProcessed()
    {
        var outcome = await Handle("msg-1", "C-STANDARD", 1000m);

        Assert.Equal(MessageOutcome.Processed, outcome);
        Assert.IsType<PaymentProcessed>(Assert.Single(_store.PublishedEvents));
    }

    [Fact]
    public async Task The_payment_its_event_and_the_inbox_record_commit_in_one_transaction()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);

        Assert.Equal(1, _unitOfWork.Commits);
        Assert.Single(_store.Payments);
        Assert.Single(_store.PublishedEvents);
        Assert.True(IsHandled("msg-1"));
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
    public async Task A_rejection_and_its_inbox_record_commit_together_so_a_redelivery_publishes_nothing()
    {
        await Handle("msg-1", "C-STANDARD", 30_000m);
        Assert.Equal(1, _unitOfWork.Commits);
        Assert.True(IsHandled("msg-1"));

        // Service Bus delivers it again, as it would after a crash before the message was completed
        var outcome = await Handle("msg-1", "C-STANDARD", 30_000m);

        Assert.Equal(MessageOutcome.Duplicate, outcome);
        Assert.Single(_store.PublishedEvents);   // still one PaymentRejected
    }

    [Fact]
    public async Task When_the_save_fails_nothing_is_kept_and_the_retry_does_the_work()
    {
        var failOnce = true;
        _unitOfWork.BeforeCommit = () =>
        {
            if (!failOnce) return;
            failOnce = false;
            throw new TimeoutException("database unavailable");
        };

        await Assert.ThrowsAsync<TimeoutException>(() => Handle("msg-1", "C-STANDARD", 1000m));
        Assert.False(IsHandled("msg-1"));   // no record without the work

        var outcome = await Handle("msg-1", "C-STANDARD", 1000m);   // Service Bus retries

        Assert.Equal(MessageOutcome.Processed, outcome);
        Assert.Single(_store.Payments);
        Assert.Single(_store.PublishedEvents);
    }

    [Fact]
    public async Task Two_deliveries_at_once_charge_once()
    {
        var command = Command("msg-1", "C-STANDARD", 1000m);

        // Another delivery of the same message commits just before this one does
        _unitOfWork.BeforeCommit = () =>
        {
            _unitOfWork.BeforeCommit = null;
            _store.Payments["msg-1"] = Payment.Create("msg-1", RequestHasher.Compute(command), "C-STANDARD",
                AccountType.Standard, 1000m, "INR", 20m, _clock.GetUtcNow());
            _store.Inbox[(ProcessPaymentMessageHandler.Consumer, "msg-1")] =
                new(RequestHasher.Compute(command), nameof(MessageOutcome.Processed));
        };

        var outcome = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.Equal(MessageOutcome.Duplicate, outcome);
        Assert.Single(_store.Payments);
        Assert.Empty(_store.PublishedEvents);   // this delivery's event was rolled back with its payment
    }

    [Fact]
    public async Task The_same_id_with_a_different_command_is_dead_lettered_without_an_event()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);

        var outcome = await Handle("msg-1", "C-STANDARD", 2000m);

        Assert.Equal(MessageOutcome.MessageIdReused, outcome);
        Assert.Single(_store.Payments);
        Assert.IsType<PaymentProcessed>(Assert.Single(_store.PublishedEvents));   // no PaymentRejected for msg-1
    }

    [Fact]
    public async Task Every_handled_command_gets_an_inbox_record()
    {
        await Handle("msg-1", "C-STANDARD", 1000m);    // processed
        await Handle("msg-2", "C-STANDARD", 30_000m);  // rejected

        Assert.Equal(nameof(MessageOutcome.Processed), _store.Inbox[(ProcessPaymentMessageHandler.Consumer, "msg-1")].Outcome);
        Assert.Equal(nameof(MessageOutcome.Rejected), _store.Inbox[(ProcessPaymentMessageHandler.Consumer, "msg-2")].Outcome);
    }
}
