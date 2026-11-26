namespace Payments.Infrastructure.Messaging;

public sealed class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    /// <summary>For local development and the emulator. Leave empty in Azure.</summary>
    public string? ConnectionString { get; init; }

    /// <summary>In Azure, e.g. "sb-payments.servicebus.windows.net". Uses managed identity, no secret.</summary>
    public string? FullyQualifiedNamespace { get; init; }

    public string TopicName { get; init; } = "payments";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ConnectionString) || !string.IsNullOrWhiteSpace(FullyQualifiedNamespace);
}
