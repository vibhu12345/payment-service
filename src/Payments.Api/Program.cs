using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Payments.Api.Auth;
using Payments.Api.Endpoints;
using Payments.Api.ErrorHandling;
using Payments.Api.Messaging;
using Payments.Application;
using Payments.Application.Diagnostics;
using Payments.Infrastructure;
using Payments.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ---------- Application and infrastructure ----------
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);

// ---------- Entry points that are not HTTP ----------
builder.Services.AddPaymentCommands(builder.Configuration);   // the "payment-commands" queue

// ---------- Errors: Problem Details for everything ----------
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

// ---------- Authentication and authorisation ----------
var useDevelopmentAuth = builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue("Auth:UseDevelopmentAuth", false);

if (useDevelopmentAuth)
{
    builder.Services.AddAuthentication(DevelopmentAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevelopmentAuthHandler>(DevelopmentAuthHandler.SchemeName, null);
}
else
{
    // Microsoft Entra ID (or any OpenID Connect provider): validate issuer, audience, lifetime and signature.
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.Authority = builder.Configuration["Auth:Authority"];
            options.Audience = builder.Configuration["Auth:Audience"];
            options.MapInboundClaims = false;   // keep "scp" and "roles" as they are in the token
        });
}

builder.Services.AddAuthorizationBuilder().AddPaymentPolicies();

// ---------- API description ----------
builder.Services.AddOpenApi();

// ---------- Health checks ----------
builder.Services.AddHealthChecks()
    .AddDbContextCheck<PaymentsDbContext>("database", tags: ["ready"]);

// ---------- OpenTelemetry: traces and metrics ----------
// Set OTEL_EXPORTER_OTLP_ENDPOINT to send them to a collector, Azure Monitor, Jaeger or Grafana.
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("payments-api"))
    .WithTracing(tracing => tracing
        .AddSource(PaymentsMetrics.Name)
        .AddSource("Azure.*")                 // Service Bus spans
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddMeter(PaymentsMetrics.Name)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter("System.Runtime")          // built-in .NET runtime metrics: GC, thread pool, exceptions
        .AddOtlpExporter());

var app = builder.Build();

// ---------- Database ----------
// For local runs and tests only. In real environments, apply EF Core migrations from the pipeline.
if (app.Configuration.GetValue("Database:EnsureCreated", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
    await db.Database.EnsureCreatedAsync();
}

// ---------- Pipeline ----------
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseAuthentication();
app.UseAuthorization();

app.MapPaymentEndpoints();
app.MapWebhookEndpoints();

// Liveness: is the process running? Readiness: can it serve traffic (database reachable)?
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

await app.RunAsync();

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
