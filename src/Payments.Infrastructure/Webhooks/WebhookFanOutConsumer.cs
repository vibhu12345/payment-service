using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Payments.Application.Webhooks;

namespace Payments.Infrastructure.Webhooks;

/// <summary>
/// Reads the "webhooks" subscription on the payments topic: the same events the ledger and notifications get.
/// Each event becomes one queued delivery per partner that subscribed to its type.
/// </summary>
internal sealed class WebhookFanOutConsumer(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    ILogger<WebhookFanOutConsumer> logger,
    string topicName,
    string subscriptionName) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = client.CreateProcessor(topicName, subscriptionName,
            new ServiceBusProcessorOptions { AutoCompleteMessages = false, MaxConcurrentCalls = 4 });

        processor.ProcessMessageAsync += async args =>
        {
            var message = args.Message;
            if (!Guid.TryParse(message.MessageId, out var eventId) || string.IsNullOrWhiteSpace(message.Subject))
            {
                await args.DeadLetterMessageAsync(message, "NotAnOutboxEvent", "Expected an outbox event: a GUID MessageId and an event type in Subject.");
                return;
            }

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var fanOut = scope.ServiceProvider.GetRequiredService<WebhookFanOutHandler>();
                await fanOut.HandleAsync(eventId, message.Subject, message.Body.ToString(), args.CancellationToken);
                await args.CompleteMessageAsync(message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not queue webhooks for event {EventId}; it will be retried", eventId);
                await args.AbandonMessageAsync(message);
            }
        };
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Service Bus error on {EntityPath}", args.EntityPath);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        try { await Task.Delay(Timeout.Infinite, stoppingToken); }
        catch (OperationCanceledException) { }
        await processor.StopProcessingAsync(CancellationToken.None);
    }
}
