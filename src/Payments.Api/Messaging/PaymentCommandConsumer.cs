using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payments.Application.Payments;

namespace Payments.Api.Messaging;

/// <summary>
/// Listens to the "payment-commands" queue and hands each message to the same payment logic as the API.
/// This class only deals with the transport: reading, completing, retrying and dead-lettering messages.
/// It runs in the API's process as a hosted service (a background task), so one image serves both entry points.
/// </summary>
internal sealed class PaymentCommandConsumer(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    IOptions<PaymentCommandOptions> options,
    ILogger<PaymentCommandConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = client.CreateProcessor(options.Value.QueueName, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,                       // complete only after the work is saved
            MaxConcurrentCalls = options.Value.MaxConcurrentCalls,
            PrefetchCount = options.Value.MaxConcurrentCalls * 2
        });

        processor.ProcessMessageAsync += HandleMessageAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Service Bus error on {EntityPath} ({Source})", args.EntityPath, args.ErrorSource);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);   // run until the app stops
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
        await processor.StopProcessingAsync(CancellationToken.None);   // finish messages in progress
    }

    private async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;

        // Messages that can never succeed go straight to the dead-letter queue, with the reason.
        if (string.IsNullOrWhiteSpace(message.MessageId))
        {
            await args.DeadLetterMessageAsync(message, "MissingMessageId", "The MessageId is the request ID and is required.");
            return;
        }

        PaymentCommandMessage? body;
        try
        {
            body = message.Body.ToObjectFromJson<PaymentCommandMessage>(System.Text.Json.JsonSerializerOptions.Web);   // camelCase JSON
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            body = null;
        }
        if (body is null)
        {
            await args.DeadLetterMessageAsync(message, "InvalidBody", "The body must be {customerId, amount, currency}.");
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<ProcessPaymentMessageHandler>();

            var outcome = await handler.HandleAsync(
                new ProcessPaymentCommand(message.MessageId, body.CustomerId, body.Amount, body.Currency),
                args.CancellationToken);

            logger.LogInformation("Payment command {RequestId}: {Outcome} (delivery {DeliveryCount})",
                message.MessageId, outcome, message.DeliveryCount);

            if (outcome == MessageOutcome.MessageIdReused)
            {
                // A sender bug: the same MessageId for a different command. Keep it for someone to look at.
                await args.DeadLetterMessageAsync(message, "MessageIdReused",
                    "This MessageId was already used for a different payment command.");
                return;
            }

            await args.CompleteMessageAsync(message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unexpected error (database down, a bug): give the message back for another try.
            // After the queue's max delivery count, Service Bus moves it to the dead-letter queue.
            logger.LogWarning(ex, "Payment command {RequestId} failed on delivery {DeliveryCount}; it will be retried",
                message.MessageId, message.DeliveryCount);
            await args.AbandonMessageAsync(message);
        }
    }
}
