namespace Payments.Infrastructure.Outbox;

/// <summary>An event waiting to be published. Saved in the same transaction as the payment.</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public string Type { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Set once the event is published. Null means still waiting.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>While set and in the future, one processor instance owns this message.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
