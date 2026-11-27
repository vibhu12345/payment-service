namespace Payments.Infrastructure.Inbox;

/// <summary>One row per message a consumer has handled. Saved in the same transaction as the work.</summary>
public sealed class InboxMessage
{
    public string Consumer { get; set; } = null!;
    public string MessageId { get; set; } = null!;

    /// <summary>SHA-256 of the message body: detects a message ID reused for a different command.</summary>
    public string RequestHash { get; set; } = null!;

    /// <summary>What happened: Processed or Rejected.</summary>
    public string Outcome { get; set; } = null!;

    public DateTimeOffset HandledAt { get; set; }
}
