namespace Payments.Application.Idempotency;

public enum ClaimOutcome
{
    /// <summary>This request now owns the key and must run the endpoint.</summary>
    Claimed,

    /// <summary>The key was already used and its response is stored. Replay it.</summary>
    Completed,

    /// <summary>Another request with this key is still running.</summary>
    InProgress,

    /// <summary>The key was used with a different request.</summary>
    Mismatch
}

public sealed record StoredResponse(int StatusCode, string? ContentType, string? Location, byte[] Body);

public sealed record ClaimResult(ClaimOutcome Outcome, StoredResponse? Response = null)
{
    public static readonly ClaimResult Claimed = new(ClaimOutcome.Claimed);
    public static readonly ClaimResult InProgress = new(ClaimOutcome.InProgress);
    public static readonly ClaimResult Mismatch = new(ClaimOutcome.Mismatch);
}

/// <summary>
/// A port, like IPaymentRepository: the API's idempotency filter uses it, Infrastructure implements it.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Inserts the key with status "Processing", committed at once, or reports who holds it.</summary>
    Task<ClaimResult> TryClaimAsync(string scope, string key, string requestHash, CancellationToken ct);

    /// <summary>Stores the response and marks the key "Completed".</summary>
    Task CompleteAsync(string scope, string key, StoredResponse response, CancellationToken ct);

    /// <summary>Deletes a key that is still "Processing", so the client can retry.</summary>
    Task ReleaseAsync(string scope, string key, CancellationToken ct);
}
