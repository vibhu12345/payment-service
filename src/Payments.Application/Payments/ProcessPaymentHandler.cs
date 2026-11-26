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
/// Processes a payment exactly once per request ID.
/// <list type="number">
/// <item>Return the stored result if this request ID was already processed.</item>
/// <item>Check the customer's limit and work out the fee.</item>
/// <item>Save the payment and its event in one transaction (outbox).</item>
/// <item>If a parallel request with the same ID won the race, return its result.</item>
/// </list>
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

        // 1. Already processed? Return the original result (never 0, never a second charge).
        var existing = await payments.GetByRequestIdAsync(command.RequestId, ct);
        if (existing is not null)
            return Replay(existing, requestHash);

        // 2. Business rules. The account type comes from the customer profile, not the request.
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

        // 3. The payment and its event are saved together, or not at all.
        payments.Add(payment);
        outbox.Enqueue(PaymentProcessed.From(payment));

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DuplicateRequestException)
        {
            // 4. Another request with the same ID was saved between our check and our insert.
            //    The unique index stopped the duplicate; answer with the winner's result.
            var winner = await payments.GetByRequestIdAsync(command.RequestId, ct)
                ?? throw new InvalidOperationException($"Duplicate reported for {command.RequestId}, but no payment was found.");
            return Replay(winner, requestHash);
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
            metrics.Rejected("idempotency_conflict");
            throw new IdempotencyConflictException(existing.RequestId);
        }

        metrics.Replayed();
        logger.LogInformation("Request {RequestId} already processed; returning the stored result", existing.RequestId);
        return PaymentResult.From(existing, isReplay: true);
    }
}
