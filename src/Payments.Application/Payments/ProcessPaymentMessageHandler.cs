using System.Text.Json;
using Microsoft.Extensions.Logging;
using Payments.Application.Abstractions;
using Payments.Application.Exceptions;
using Payments.Application.Idempotency;
using Payments.Domain.Exceptions;

namespace Payments.Application.Payments;

public enum MessageOutcome
{
    /// <summary>A new payment was saved; <see cref="PaymentProcessed"/> goes out through the outbox.</summary>
    Processed,

    /// <summary>The command was already handled; nothing new is saved or published.</summary>
    Duplicate,

    /// <summary>The command was refused; <see cref="PaymentRejected"/> goes out through the outbox.</summary>
    Rejected,

    /// <summary>Another delivery of the same command is still running. Leave the message for a later retry.</summary>
    InProgress
}

/// <summary>
/// The second entry point: a payment command from a queue instead of an HTTP request.
/// It uses the same idempotency store as the API's filter (claim the request ID first), then runs the same
/// <see cref="ProcessPaymentHandler"/>. Because nobody waits for a response, outcomes become events.
/// </summary>
public sealed class ProcessPaymentMessageHandler(
    ProcessPaymentHandler payments,
    IIdempotencyStore idempotency,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<ProcessPaymentMessageHandler> logger)
{
    /// <summary>Queue keys live in their own scope, apart from HTTP keys.</summary>
    public const string Scope = "queue:payment-commands";

    public async Task<MessageOutcome> HandleAsync(ProcessPaymentCommand command, CancellationToken ct)
    {
        var requestHash = RequestHasher.Compute(command);

        // 1. Claim the request ID, exactly as the HTTP filter does.
        var claim = await idempotency.TryClaimAsync(Scope, command.RequestId, requestHash, ct);
        switch (claim.Outcome)
        {
            case ClaimOutcome.Completed:
                logger.LogInformation("Payment command {RequestId} was already handled; skipping", command.RequestId);
                return MessageOutcome.Duplicate;   // no second payment, and no second PaymentRejected

            case ClaimOutcome.InProgress:
                return MessageOutcome.InProgress;

            case ClaimOutcome.Mismatch:
                // The ID belongs to a different command: refuse this one, but leave the original's record alone
                await PublishRejectionAsync(command, "request_id_reused",
                    $"Request ID '{command.RequestId}' was already used with a different command.", ct);
                return MessageOutcome.Rejected;
        }

        // 2. This delivery owns the ID. Do the work; on an unexpected error, release the claim for the retry.
        MessageOutcome outcome;
        try
        {
            outcome = await ProcessAsync(command, ct);
        }
        catch
        {
            await idempotency.ReleaseAsync(Scope, command.RequestId, CancellationToken.None);
            throw;
        }

        // 3. Remember the outcome. If this fails, the claim expires, and a redelivery stops at the unique index.
        try
        {
            var record = JsonSerializer.SerializeToUtf8Bytes(new { outcome = outcome.ToString() }, JsonSerializerOptions.Web);
            await idempotency.CompleteAsync(Scope, command.RequestId,
                new StoredResponse(outcome == MessageOutcome.Rejected ? 422 : 201, "application/json", null, record),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not mark payment command {RequestId} as handled", command.RequestId);
        }

        return outcome;
    }

    private async Task<MessageOutcome> ProcessAsync(ProcessPaymentCommand command, CancellationToken ct)
    {
        string reason;
        string detail;
        try
        {
            var result = await payments.HandleAsync(command, ct);
            return result.IsReplay ? MessageOutcome.Duplicate : MessageOutcome.Processed;
        }
        catch (RequestValidationException e) { (reason, detail) = ("invalid_request", string.Join(" ", e.Errors.SelectMany(error => error.Value))); }
        catch (CustomerNotFoundException e) { (reason, detail) = ("customer_not_found", e.Message); }
        catch (LimitExceededException e) { (reason, detail) = ("limit_exceeded", e.Message); }
        catch (IdempotencyConflictException e) { (reason, detail) = ("request_id_reused", e.Message); }
        catch (DomainException e) { (reason, detail) = ("business_rule", e.Message); }

        // A rejection is a result, not a failure: tell the sender through an event.
        await PublishRejectionAsync(command, reason, detail, ct);
        return MessageOutcome.Rejected;
    }

    private async Task PublishRejectionAsync(ProcessPaymentCommand command, string reason, string detail, CancellationToken ct)
    {
        logger.LogWarning("Payment command {RequestId} rejected: {Reason}", command.RequestId, reason);
        outbox.Enqueue(new PaymentRejected(
            command.RequestId, command.CustomerId, command.Amount, command.Currency, reason, detail, clock.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(ct);
    }
}
