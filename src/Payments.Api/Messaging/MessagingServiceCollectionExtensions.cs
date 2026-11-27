using Payments.Infrastructure.Messaging;

namespace Payments.Api.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// The second entry point: payment commands from the "payment-commands" queue.
    /// Infrastructure supplies the <c>ServiceBusClient</c>; this adapter decides what a message means.
    /// </summary>
    public static IServiceCollection AddPaymentCommands(this IServiceCollection services, IConfiguration configuration)
    {
        var serviceBus = configuration.GetSection(ServiceBusOptions.SectionName).Get<ServiceBusOptions>() ?? new ServiceBusOptions();

        services.AddOptions<PaymentCommandOptions>()
            .Bind(configuration.GetSection(PaymentCommandOptions.SectionName))
            .Validate(o => !o.Enabled || serviceBus.IsConfigured, "PaymentCommands:Enabled needs ServiceBus to be configured.")
            .Validate(o => o.MaxConcurrentCalls is > 0 and <= 100, "PaymentCommands:MaxConcurrentCalls must be between 1 and 100.")
            .ValidateOnStart();

        services.AddScoped<ProcessPaymentMessageHandler>();

        if (serviceBus.IsConfigured && configuration.GetValue(PaymentCommandOptions.SectionName + ":Enabled", defaultValue: false))
            services.AddHostedService<PaymentCommandConsumer>();

        return services;
    }
}
