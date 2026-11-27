using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Payments.Application.Exceptions;
using Payments.Domain.Exceptions;

namespace Payments.Api.ErrorHandling;

/// <summary>
/// Turns known exceptions into Problem Details (RFC 9457) responses.
/// Anything else falls through to the default 500 response, without a stack trace.
/// </summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        ProblemDetails? details = exception switch
        {
            RequestValidationException e => new HttpValidationProblemDetails(e.Errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The request is not valid."
            },
            IdempotencyConflictException e => Problem(StatusCodes.Status422UnprocessableEntity,
                "Idempotency key reused with a different request.", e.Message),
            LimitExceededException e => Problem(StatusCodes.Status422UnprocessableEntity,
                "Payment limit exceeded.", e.Message, ("limit", e.Limit)),
            CustomerNotFoundException e => Problem(StatusCodes.Status422UnprocessableEntity,
                "Unknown customer.", e.Message),
            DomainException e => Problem(StatusCodes.Status422UnprocessableEntity,
                "The payment breaks a business rule.", e.Message),
            _ => null
        };

        if (details is null)
            return false;

        httpContext.Response.StatusCode = details.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = details,
            Exception = exception
        });
    }

    private static ProblemDetails Problem(int status, string title, string detail, params (string Key, object Value)[] extensions)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        foreach (var (key, value) in extensions)
            problem.Extensions[key] = value;
        return problem;
    }
}
