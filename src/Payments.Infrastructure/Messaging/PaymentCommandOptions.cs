namespace Payments.Infrastructure.Messaging;

/// <summary>Settings for the queue entry point ("PaymentCommands").</summary>
public sealed class PaymentCommandOptions
{
    public const string SectionName = "PaymentCommands";

    /// <summary>Listen to the queue. Needs Service Bus to be configured.</summary>
    public bool Enabled { get; init; }

    public string QueueName { get; init; } = "payment-commands";

    /// <summary>How many messages this instance handles at once.</summary>
    public int MaxConcurrentCalls { get; init; } = 8;
}

/// <summary>The message body on the queue. The Service Bus MessageId is the request ID.</summary>
public sealed record PaymentCommandMessage(string CustomerId, decimal Amount, string Currency);
