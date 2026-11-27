namespace Payments.Application.Idempotency;

/// <summary>Settings for idempotent endpoints, from configuration ("Idempotency").</summary>
public sealed class IdempotencyOptions
{
    public const string SectionName = "Idempotency";

    /// <summary>The request header that carries the key.</summary>
    public string HeaderName { get; set; } = "Idempotency-Key";

    public int MaxKeyLength { get; set; } = 100;

    /// <summary>
    /// How long a "Processing" claim is valid. Must be longer than the slowest normal request.
    /// After it passes, the request is treated as crashed and another request may take the key over.
    /// </summary>
    public TimeSpan ProcessingTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Seconds sent in Retry-After when a request with the same key is still running.</summary>
    public int RetryAfterSeconds { get; set; } = 1;
}
