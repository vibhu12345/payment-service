namespace Payments.Infrastructure.Idempotency;

public enum IdempotencyStatus
{
    Processing = 0,
    Completed = 1
}

/// <summary>One row per scope and key. Inserted before the endpoint runs.</summary>
public sealed class IdempotencyKey
{
    public string Scope { get; set; } = null!;
    public string Key { get; set; } = null!;

    /// <summary>SHA-256 of the request's bound arguments: detects a key reused with a different request.</summary>
    public string RequestHash { get; set; } = null!;

    public IdempotencyStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>While "Processing", the claim is valid until this time.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    // The stored response, replayed for retries
    public int? ResponseStatusCode { get; set; }
    public string? ResponseContentType { get; set; }
    public string? ResponseLocation { get; set; }
    public byte[]? ResponseBody { get; set; }
}
