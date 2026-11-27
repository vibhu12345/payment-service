using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Payments.Application.Diagnostics;
using Payments.Application.Fees;
using Payments.Application.Payments;

namespace Payments.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<FeeOptions>()
            .Bind(configuration.GetSection(FeeOptions.SectionName))
            .Validate(o => o.Rates.Count > 0, "At least one fee rate must be configured under Fees:Rates.")
            .Validate(o => o.Rates.Values.All(rate => rate is >= 0 and <= 1), "Fee rates must be between 0 and 1.")
            .Validate(o => Enum.GetValues<Domain.Payments.AccountType>().All(o.Rates.ContainsKey),
                "Every account type needs a fee rate.")
            .ValidateOnStart();   // a bad configuration stops the app at startup, not on the first payment

        services.AddOptions<Webhooks.WebhookOptions>()
            .Bind(configuration.GetSection(Webhooks.WebhookOptions.SectionName))
            .Validate(o => o.MaxAttempts is > 0 and <= 20, "Webhooks:MaxAttempts must be between 1 and 20.")
            .Validate(o => o.Timeout > TimeSpan.Zero && o.Timeout <= TimeSpan.FromSeconds(30), "Webhooks:Timeout must be at most 30 seconds.")
            .ValidateOnStart();
        services.AddScoped<Webhooks.WebhookFanOutHandler>();
        services.AddScoped<Webhooks.WebhookSubscriptionService>();

        services.AddSingleton<FeeCalculator>();
        services.AddSingleton<PaymentsMetrics>();
        services.AddScoped<ProcessPaymentHandler>();
        services.AddScoped<GetPaymentHandler>();
        services.AddScoped<ProcessPaymentMessageHandler>();   // the queue entry point

        return services;
    }
}
