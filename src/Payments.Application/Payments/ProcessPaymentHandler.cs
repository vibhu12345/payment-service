using Microsoft.Extensions.Logging;
using Payments.Application.Abstractions;
using Payments.Application.Customers;
using Payments.Application.Diagnostics;
using Payments.Application.Exceptions;
using Payments.Application.Fees;
using Payments.Domain.Exceptions;
using Payments.Domain.Payments;

namespace Payments.Application.Payments;

/// <summary>
/// Processes one payment: check the limit, work out the fee, and save the payment with its event.
/// Retries and parallel requests are handled before this runs, by the reusable idempotency filter
/// on the endpoint (<c>.WithIdempotency()</c>). The unique index on Payments.RequestId is the final
/// guard: if a second payment with the same ID is ever saved, this returns the first one.
/// </summary>
public sealed class ProcessPaymentHandler(
    IPaymentRepository payments,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    ICustomerProfileProvider customers,
    FeeCalculator fees,
    TimeProvider clock,
    PaymentsMetrics metrics,
    ILogger<ProcessPaymentHandler> logger)
{
    public async Task<PaymentResult> HandleAsync(ProcessPaymentCommand command, CancellationToken ct)
    {
        using var activity = PaymentsMetrics.ActivitySource.StartActivity("ProcessPayment");
        activity?.SetTag("payment.request_id", command.RequestId);

        ProcessPaymentValidator.ThrowIfInvalid(command);
        var requestHash = RequestHasher.Compute(command);

        // 1. Business rules. The account type comes from the customer profile, never from the request.
        var customer = await customers.GetAsync(command.CustomerId, ct);
        if (customer is null)
        {
            metrics.Rejected("customer_not_found");
            throw new CustomerNotFoundException(command.CustomerId);
        }

        if (command.Amount > customer.PerTransactionLimit)
        {
            metrics.Rejected("limit_exceeded");
            logger.LogWarning("Payment {RequestId} rejected: amount {Amount} is over the limit for customer {CustomerId}",
                command.RequestId, command.Amount, command.CustomerId);
            throw new LimitExceededException(command.CustomerId, command.Amount, customer.PerTransactionLimit);
        }

        var fee = fees.Calculate(customer.AccountType, command.Amount);

        var payment = Payment.Create(
            command.RequestId, requestHash, command.CustomerId, customer.AccountType,
            command.Amount, command.Currency, fee, clock.GetUtcNow());

        // 2. The payment and its event are saved together, or not at all (outbox).
        payments.Add(payment);
        outbox.Enqueue(PaymentProcessed.From(payment));

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DuplicateRequestException)
        {
            // 3. Final guard: a payment with this request ID already exists. Return it.
            var existing = await payments.GetByRequestIdAsync(command.RequestId, ct)
                ?? throw new InvalidOperationException($"Duplicate reported for {command.RequestId}, but no payment was found.");
            return Replay(existing, requestHash);
        }

        metrics.Processed(payment.Currency, payment.Amount);
        logger.LogInformation("Payment {PaymentId} processed for request {RequestId}, customer {CustomerId}, fee {Fee}",
            payment.Id, payment.RequestId, payment.CustomerId, payment.Fee);

        return PaymentResult.From(payment, isReplay: false);
    }

    private PaymentResult Replay(Payment existing, string requestHash)
    {
        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
        {
            metrics.Rejected("idempotency_mismatch");
            throw new IdempotencyConflictException(existing.RequestId);
        }

        metrics.Replayed();
        return PaymentResult.From(existing, isReplay: true);
    }
}
