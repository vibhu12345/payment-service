namespace Payments.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Turn the background publisher off, for example in tests.</summary>
    public bool Enabled { get; init; } = true;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);
    public int BatchSize { get; init; } = 50;

    /// <summary>How long one instance owns a claimed message before another instance may retry it.</summary>
    public TimeSpan LockDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>After this many failures a message is left for investigation (a poison message).</summary>
    public int MaxAttempts { get; init; } = 10;
}
