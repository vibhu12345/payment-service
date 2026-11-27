using Microsoft.Extensions.Logging;
using Payments.Application.Abstractions;
using Payments.Application.Exceptions;
using Payments.Application.Payments;
using Payments.Domain.Exceptions;

namespace Payments.Api.Messaging;

public enum MessageOutcome
{
    /// <summary>A new payment was saved; <see cref="PaymentProcessed"/> goes out through the outbox.</summary>
    Processed,

    /// <summary>The message was already handled; nothing new is saved or published.</summary>
    Duplicate,

    /// <summary>The command was refused; <see cref="PaymentRejected"/> goes out through the outbox.</summary>
    Rejected,

    /// <summary>The message ID was already used for a different command. The consumer dead-letters it.</summary>
    MessageIdReused
}

/// <summary>
/// The queue's version of the HTTP edge: an inbound adapter, so it lives in the Api project next to the endpoints.
/// It runs the same <see cref="ProcessPaymentHandler"/> as the API, and turns the outcome into an event,
/// because nobody waits for a response.
///
/// Duplicates are stopped by an inbox: the "handled" record is saved in the same transaction as the payment
/// or the rejection event. So either the work and the record commit together, or neither does, and a redelivery
/// after a crash can never charge twice or publish a second <see cref="PaymentRejected"/>.
/// </summary>
public sealed class ProcessPaymentMessageHandler(
    ProcessPaymentHandler payments,
    IInbox inbox,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<ProcessPaymentMessageHandler> logger)
{
    /// <summary>The inbox name for this consumer. Each consumer keeps its own records.</summary>
    public const string Consumer = "payment-commands";

    public async Task<MessageOutcome> HandleAsync(ProcessPaymentCommand command, CancellationToken ct)
    {
        var requestHash = RequestHasher.Compute(command);

        // 1. A quick check: was this message handled before? (The commit below is the real guard.)
        var handled = await inbox.FindAsync(Consumer, command.RequestId, ct);
        if (handled is not null)
        {
            if (handled.RequestHash != requestHash)
                return MessageIdReused(command);

            logger.LogInformation("Payment command {RequestId} was already handled ({Outcome}); skipping",
                command.RequestId, handled.Outcome);
            return MessageOutcome.Duplicate;
        }

        // 2. Stage the inbox record. ProcessPaymentHandler's save commits it with the payment and its event.
        inbox.MarkHandled(Consumer, command.RequestId, requestHash, nameof(MessageOutcome.Processed));

        string reason;
        string detail;
        try
        {
            var result = await payments.HandleAsync(command, ct);
            if (!result.IsReplay)
                return MessageOutcome.Processed;

            // The payment already existed: another delivery won the race, or an HTTP request used the same ID.
            // That save dropped our staged record, so record the message now (a lost race here is fine).
            await RecordDuplicateAsync(command, requestHash, ct);
            return MessageOutcome.Duplicate;
        }
        catch (IdempotencyConflictException)
        {
            return MessageIdReused(command);   // a payment with this ID exists, for a different command
        }
        catch (RequestValidationException e) { (reason, detail) = ("invalid_request", string.Join(" ", e.Errors.SelectMany(error => error.Value))); }
        catch (CustomerNotFoundException e) { (reason, detail) = ("customer_not_found", e.Message); }
        catch (LimitExceededException e) { (reason, detail) = ("limit_exceeded", e.Message); }
        catch (DomainException e) { (reason, detail) = ("business_rule", e.Message); }

        // 3. A rejection is a result, not a failure. The event and the inbox record commit together.
        inbox.MarkHandled(Consumer, command.RequestId, requestHash, nameof(MessageOutcome.Rejected));
        outbox.Enqueue(new PaymentRejected(
            command.RequestId, command.CustomerId, command.Amount, command.Currency, reason, detail, clock.GetUtcNow()));
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DuplicateRequestException)
        {
            return MessageOutcome.Duplicate;   // another delivery of the same message committed first
        }

        logger.LogWarning("Payment command {RequestId} rejected: {Reason}", command.RequestId, reason);
        return MessageOutcome.Rejected;
    }

    private async Task RecordDuplicateAsync(ProcessPaymentCommand command, string requestHash, CancellationToken ct)
    {
        inbox.MarkHandled(Consumer, command.RequestId, requestHash, nameof(MessageOutcome.Processed));
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DuplicateRequestException)
        {
            // the other delivery already recorded it
        }
    }

    private MessageOutcome MessageIdReused(ProcessPaymentCommand command)
    {
        // Not an event: a PaymentRejected with this request ID would tell subscribers the original payment failed.
        logger.LogWarning("Payment command {RequestId} reuses a message ID that belongs to a different command",
            command.RequestId);
        return MessageOutcome.MessageIdReused;
    }
}
