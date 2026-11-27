using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Payments.Api.Auth;
using Payments.Api.Contracts;
using Payments.Api.Idempotency;
using Payments.Application.Payments;

namespace Payments.Api.Endpoints;

public static class PaymentEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/payments").WithTags("Payments");

        group.MapPost("/", CreatePaymentAsync)
            .RequireAuthorization(AuthPolicies.PaymentsWrite)
            .WithIdempotency()   // retries with the same Idempotency-Key get the first response
            .WithName("CreatePayment")
            .WithSummary("Process a payment exactly once per Idempotency-Key")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{requestId}", GetPaymentAsync)
            .RequireAuthorization(AuthPolicies.PaymentsRead)
            .WithName("GetPayment")
            .WithSummary("Get a payment by its Idempotency-Key");

        return app;
    }

    // 201 for a new payment. The idempotency filter around it replays that response for retries,
    // answers 409 while a request with the same key is running, and 422 for the same key with a different body.
    private static async Task<Results<Created<PaymentResponse>, Ok<PaymentResponse>>> CreatePaymentAsync(
        [FromHeader(Name = IdempotencyHeader)] string? idempotencyKey,
        CreatePaymentRequest body,
        ProcessPaymentHandler handler,
        CancellationToken ct)
    {
        var command = new ProcessPaymentCommand(idempotencyKey ?? string.Empty, body.CustomerId, body.Amount, body.Currency);
        var result = await handler.HandleAsync(command, ct);
        var response = PaymentResponse.From(result);

        return result.IsReplay
            ? TypedResults.Ok(response)
            : TypedResults.Created($"/payments/{Uri.EscapeDataString(result.RequestId)}", response);
    }

    private static async Task<Results<Ok<PaymentResponse>, NotFound>> GetPaymentAsync(
        string requestId,
        GetPaymentHandler handler,
        CancellationToken ct)
    {
        var result = await handler.HandleAsync(requestId, ct);
        return result is null ? TypedResults.NotFound() : TypedResults.Ok(PaymentResponse.From(result));
    }
}
