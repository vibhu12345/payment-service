using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payments.Application.Idempotency;
using Payments.Infrastructure.Idempotency;

namespace Payments.Infrastructure.Persistence;

/// <summary>Stores idempotency keys in the payments database, next to the payments themselves.</summary>
internal sealed class EfIdempotencyStore(
    PaymentsDbContext db,
    TimeProvider clock,
    IOptions<IdempotencyOptions> options) : IIdempotencyStore
{
    private const int MaxAttempts = 3;

    private DbSet<IdempotencyKey> Keys => db.Set<IdempotencyKey>();

    public async Task<ClaimResult> TryClaimAsync(string scope, string key, string requestHash, CancellationToken ct)
    {
        // A few attempts, because the existing row can be released between our insert and our read.
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var now = clock.GetUtcNow();
            var lockedUntil = now + options.Value.ProcessingTimeout;
            var processing = nameof(IdempotencyStatus.Processing);

            try
            {
                // A plain INSERT, committed on its own: the claim is visible to every server immediately.
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO IdempotencyKeys (Scope, [Key], RequestHash, Status, CreatedAt, LockedUntil)
                    VALUES ({scope}, {key}, {requestHash}, {processing}, {now}, {lockedUntil})
                    """, ct);
                return ClaimResult.Claimed;
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                // The key is taken. Read the row to decide.
            }

            var existing = await Keys.AsNoTracking()
                .FirstOrDefaultAsync(k => k.Scope == scope && k.Key == key, ct);

            if (existing is null)
                continue;   // released in the meantime: try to claim again

            // Still running: answer "in progress" whatever the body, as the IETF draft describes.
            if (existing.Status == IdempotencyStatus.Processing && existing.LockedUntil > now)
                return ClaimResult.InProgress;

            if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                return ClaimResult.Mismatch;

            if (existing.Status == IdempotencyStatus.Completed)
                return new ClaimResult(ClaimOutcome.Completed, new StoredResponse(
                    existing.ResponseStatusCode ?? 200, existing.ResponseContentType,
                    existing.ResponseLocation, existing.ResponseBody ?? []));

            // "Processing" past its timeout: the earlier request probably crashed. Take it over,
            // but only if nobody else did first. The WHERE clause makes this one atomic step.
            var takenOver = await Keys
                .Where(k => k.Scope == scope && k.Key == key
                         && k.Status == IdempotencyStatus.Processing
                         && k.LockedUntil <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.LockedUntil, lockedUntil), ct);

            return takenOver == 1 ? ClaimResult.Claimed : ClaimResult.InProgress;
        }

        return ClaimResult.InProgress;
    }

    public Task CompleteAsync(string scope, string key, StoredResponse response, CancellationToken ct) =>
        Keys.Where(k => k.Scope == scope && k.Key == key)
            .ExecuteUpdateAsync(s => s
                .SetProperty(k => k.Status, IdempotencyStatus.Completed)
                .SetProperty(k => k.CompletedAt, clock.GetUtcNow())
                .SetProperty(k => k.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(k => k.ResponseStatusCode, (int?)response.StatusCode)
                .SetProperty(k => k.ResponseContentType, response.ContentType)
                .SetProperty(k => k.ResponseLocation, response.Location)
                .SetProperty(k => k.ResponseBody, response.Body), ct);

    public Task ReleaseAsync(string scope, string key, CancellationToken ct) =>
        Keys.Where(k => k.Scope == scope && k.Key == key && k.Status == IdempotencyStatus.Processing)
            .ExecuteDeleteAsync(ct);
}
