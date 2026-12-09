using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payments.Application.Abstractions;
using Payments.Application.Customers;
using Payments.Application.Idempotency;
using Payments.Application.Webhooks;
using Payments.Infrastructure.Customers;
using Payments.Infrastructure.Messaging;
using Payments.Infrastructure.Outbox;
using Payments.Infrastructure.Persistence;
using Payments.Infrastructure.Webhooks;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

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
        AddWebhooks(services, configuration);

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
        services.AddScoped<IInbox, EfInbox>();   // queue consumers: "handled" records, saved with the work

        // Idempotency: the API's .WithIdempotency() filter uses this store
        services.AddScoped<IIdempotencyStore, EfIdempotencyStore>();
        services.AddOptions<IdempotencyOptions>()
            .Bind(configuration.GetSection(IdempotencyOptions.SectionName))
            .Validate(o => o.ProcessingTimeout > TimeSpan.Zero, "Idempotency:ProcessingTimeout must be positive.")
            .Validate(o => o.MaxKeyLength is > 0 and <= 200, "Idempotency:MaxKeyLength must be between 1 and 200.")
            .ValidateOnStart();
    }

    private static void AddCaching(IServiceCollection services, IConfiguration configuration)
    {
        // FusionCache is the implementation behind Microsoft's HybridCache interface: code depends on HybridCache,
        // and FusionCache adds fail-safe, timeouts, eager refresh and a backplane. See docs/adr/0011.
        var fusion = services.AddFusionCache()
            .WithDefaultEntryOptions(new FusionCacheEntryOptions
            {
                Duration = TimeSpan.FromMinutes(5),               // fresh for 5 minutes (Redis, when configured)
                MemoryCacheDuration = TimeSpan.FromMinutes(1),    // the in-memory level on each instance

                // Fail-safe: if the Customer service fails, serve the last good profile for up to 30 minutes
                IsFailSafeEnabled = true,
                FailSafeMaxDuration = TimeSpan.FromMinutes(30),
                FailSafeThrottleDuration = TimeSpan.FromSeconds(30),   // then try the service again

                // Timeouts: with a stale value to fall back on, do not wait more than 500 ms for the service.
                // The call finishes in the background and refreshes the cache. Never wait more than 5 s.
                FactorySoftTimeout = TimeSpan.FromMilliseconds(500),
                FactoryHardTimeout = TimeSpan.FromSeconds(5),

                // Eager refresh: after 80% of the duration, refresh in the background, so hot keys rarely expire
                EagerRefreshThreshold = 0.8f
            })
            .WithSerializer(new FusionCacheSystemTextJsonSerializer());

        var redis = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redis;
                options.InstanceName = "payments:";
            });

            fusion
                .WithRegisteredDistributedCache()   // Redis becomes the shared second level (L2)
                .WithBackplane(new RedisBackplane(new RedisBackplaneOptions { Configuration = redis }));   // tells other instances to drop their L1 copy
        }

        fusion.AsHybridCache();   // register FusionCache as the HybridCache implementation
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

    private static void AddWebhooks(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IWebhookStore, EfWebhookStore>();
        services.AddScoped<WebhookSender>();

        // A dedicated client: SSRF-safe connections, no redirects, a short timeout, and no automatic retries,
        // because the delivery processor owns the retry schedule.
        services.AddHttpClient(WebhookSender.ClientName, (sp, client) =>
                client.Timeout = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<WebhookOptions>>().Value.Timeout)
            .ConfigurePrimaryHttpMessageHandler(sp =>
                SafeWebhookHandler.Create(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<WebhookOptions>>().Value));

        if (!configuration.GetValue(WebhookOptions.SectionName + ":Enabled", defaultValue: false))
            return;

        services.AddHostedService<WebhookDeliveryProcessor>();

        // With Service Bus, webhooks read the events from their own topic subscription.
        // Without it (local runs), LoggingEventPublisher hands events to the fan-out directly.
        var serviceBus = configuration.GetSection(ServiceBusOptions.SectionName).Get<ServiceBusOptions>() ?? new ServiceBusOptions();
        if (serviceBus.IsConfigured)
        {
            var subscription = configuration[WebhookOptions.SectionName + ":TopicSubscription"] ?? "webhooks";
            services.AddHostedService(sp => new WebhookFanOutConsumer(
                sp.GetRequiredService<ServiceBusClient>(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WebhookFanOutConsumer>>(),
                serviceBus.TopicName,
                subscription));
        }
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
