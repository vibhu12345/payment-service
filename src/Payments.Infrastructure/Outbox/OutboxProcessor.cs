using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payments.Infrastructure.Messaging;
using Payments.Infrastructure.Persistence;

namespace Payments.Infrastructure.Outbox;

/// <summary>
/// Publishes outbox messages in the background.
/// Several instances can run at once: each claims a batch with UPDLOCK and READPAST,
/// so two instances never take the same rows.
/// Delivery is at least once: if the process stops after sending but before marking a message,
/// it is sent again. The stable MessageId lets consumers drop the repeat.
/// </summary>
internal sealed class OutboxProcessor(
    IServiceScopeFactory scopeFactory,
    IEventPublisher publisher,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxProcessor> logger) : BackgroundService
{
    private readonly OutboxOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.PollInterval, clock);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // Keep going while batches are full, so a backlog drains quickly.
                int published;
                do
                {
                    published = await ProcessBatchAsync(stoppingToken);
                }
                while (published == _options.BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Never let one bad batch stop the processor.
                logger.LogError(ex, "Outbox batch failed; will retry on the next tick");
            }
        }
    }

    private async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        var now = clock.GetUtcNow();
        var lockedUntil = now + _options.LockDuration;
        var batchSize = _options.BatchSize;
        var maxAttempts = _options.MaxAttempts;

        // Claim a batch atomically. READPAST skips rows another instance has locked.
        var messages = await db.OutboxMessages
            .FromSql($"""
                WITH batch AS (
                    SELECT TOP ({batchSize}) *
                    FROM OutboxMessages WITH (ROWLOCK, UPDLOCK, READPAST)
                    WHERE ProcessedAt IS NULL
                      AND Attempts < {maxAttempts}
                      AND (LockedUntil IS NULL OR LockedUntil < {now})
                    ORDER BY OccurredAt
                )
                UPDATE batch SET LockedUntil = {lockedUntil}
                OUTPUT inserted.*;
                """)
            .ToListAsync(ct);

        foreach (var message in messages)
        {
            try
            {
                await publisher.PublishAsync(message, ct);
                message.ProcessedAt = clock.GetUtcNow();
                message.LockedUntil = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                // Exponential backoff: 2, 4, 8 ... seconds, at most 5 minutes.
                var delay = TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, message.Attempts)));
                message.LockedUntil = clock.GetUtcNow() + delay;

                if (message.Attempts >= maxAttempts)
                    logger.LogCritical(ex, "Outbox message {MessageId} ({EventType}) failed {Attempts} times and will not be retried",
                        message.Id, message.Type, message.Attempts);
                else
                    logger.LogWarning(ex, "Publishing outbox message {MessageId} failed (attempt {Attempts})",
                        message.Id, message.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        return messages.Count;
    }
}
