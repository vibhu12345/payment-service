namespace Payments.Application.Exceptions;

/// <summary>The request is malformed. Maps to 400 with a list of errors per field.</summary>
public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : Exception("One or more validation errors occurred.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// The same request ID was saved before with a different body. Maps to 422.
/// (Normally the idempotency filter answers this first; this covers calls that bypass it.)
/// </summary>
public sealed class IdempotencyConflictException(string requestId)
    : Exception($"Request ID '{requestId}' was already used with a different request body.")
{
    public string RequestId { get; } = requestId;
}

/// <summary>The customer does not exist. Maps to 422.</summary>
public sealed class CustomerNotFoundException(string customerId)
    : Exception($"Customer '{customerId}' was not found.")
{
    public string CustomerId { get; } = customerId;
}

/// <summary>
/// Thrown by the unit of work when the database rejects a second payment with the same request ID
/// (a unique index violation). This is how duplicates are stopped across servers.
/// </summary>
public sealed class DuplicateRequestException(Exception inner)
    : Exception("A payment with this request ID already exists.", inner);
