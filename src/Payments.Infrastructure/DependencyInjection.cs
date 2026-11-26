using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payments.Application.Abstractions;
using Payments.Application.Customers;
using Payments.Infrastructure.Customers;
using Payments.Infrastructure.Messaging;
using Payments.Infrastructure.Outbox;
using Payments.Infrastructure.Persistence;

namespace Payments.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        AddPersistence(services, configuration);
        AddCaching(services, configuration);
        AddCustomerProfiles(services, configuration);
        AddMessaging(services, configuration);

        return services;
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Payments")
            ?? throw new InvalidOperationException("Connection string 'Payments' is missing.");

        services.AddDbContext<PaymentsDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
                sql.EnableRetryOnFailure(maxRetryCount: 5)));   // retries transient Azure SQL errors

        services.AddScoped<IPaymentRepository, EfPaymentRepository>();
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
    }

    private static void AddCaching(IServiceCollection services, IConfiguration configuration)
    {
        // Redis becomes the shared second level (L2) of HybridCache when configured.
        var redis = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redis;
                options.InstanceName = "payments:";
            });
        }

        services.AddHybridCache(options =>
        {
            options.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromMinutes(5),
                LocalCacheExpiration = TimeSpan.FromMinutes(1)
            };
        });
    }

    private static void AddCustomerProfiles(IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["CustomerService:BaseUrl"];

        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            services.AddHttpClient<ICustomerProfileSource, CustomerProfileApiClient>(client =>
                {
                    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
                })
                .AddStandardResilienceHandler();   // timeout, retry with backoff, circuit breaker
        }
        else
        {
            services.Configure<LocalCustomersOptions>(configuration.GetSection(LocalCustomersOptions.SectionName));
            services.AddSingleton<ICustomerProfileSource, ConfigurationCustomerProfileSource>();
        }

        // Scoped, not singleton: it uses a typed HttpClient, which must not be captured for the app's lifetime.
        services.AddScoped<ICustomerProfileProvider, CachedCustomerProfileProvider>();
    }

    private static void AddMessaging(IServiceCollection services, IConfiguration configuration)
    {
        var serviceBus = configuration.GetSection(ServiceBusOptions.SectionName).Get<ServiceBusOptions>() ?? new ServiceBusOptions();

        if (serviceBus.IsConfigured)
        {
            services.AddSingleton(_ => string.IsNullOrWhiteSpace(serviceBus.ConnectionString)
                ? new ServiceBusClient(serviceBus.FullyQualifiedNamespace!, new DefaultAzureCredential())   // managed identity in Azure
                : new ServiceBusClient(serviceBus.ConnectionString));
            services.AddSingleton(sp => sp.GetRequiredService<ServiceBusClient>().CreateSender(serviceBus.TopicName));
            services.AddSingleton<IEventPublisher, ServiceBusEventPublisher>();
        }
        else
        {
            services.AddSingleton<IEventPublisher, LoggingEventPublisher>();
        }

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .Validate(o => o.BatchSize is > 0 and <= 500, "Outbox:BatchSize must be between 1 and 500.")
            .Validate(o => o.MaxAttempts > 0, "Outbox:MaxAttempts must be positive.")
            .ValidateOnStart();

        if (configuration.GetValue(OutboxOptions.SectionName + ":Enabled", defaultValue: true))
            services.AddHostedService<OutboxProcessor>();
    }
}
