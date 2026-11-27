using Microsoft.AspNetCore.Http.HttpResults;
using Payments.Api.Auth;
using Payments.Application.Webhooks;

namespace Payments.Api.Endpoints;

public sealed record CreateWebhookRequest(string Name, string Url, string[] EventTypes);

/// <summary>The secret is returned once, at creation. Listings never show it.</summary>
public sealed record CreatedWebhookResponse(Guid Id, string Name, string Url, string[] EventTypes, string Secret);

public sealed record WebhookResponse(Guid Id, string Name, string Url, string[] EventTypes, bool IsActive, DateTimeOffset CreatedAt)
{
    public static WebhookResponse From(WebhookSubscription s) =>
        new(s.Id, s.Name, s.Url, s.EventTypes.Split(','), s.IsActive, s.CreatedAt);
}

public sealed record WebhookDeliveryResponse(
    Guid Id, Guid EventId, string EventType, string Status, int Attempts,
    DateTimeOffset NextAttemptAt, int? LastStatusCode, string? LastError, DateTimeOffset? DeliveredAt)
{
    public static WebhookDeliveryResponse From(WebhookDelivery d) =>
        new(d.Id, d.EventId, d.EventType, d.Status.ToString(), d.Attempts, d.NextAttemptAt, d.LastStatusCode, d.LastError, d.DeliveredAt);
}

/// <summary>
/// Partners' webhook endpoints are registered here, in advance, by someone with the Webhooks.Manage permission.
/// A payment request can never carry a callback URL.
/// </summary>
public static class WebhookEndpoints
{
    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/webhooks").WithTags("Webhooks").RequireAuthorization(AuthPolicies.WebhooksManage);

        group.MapPost("/subscriptions", async Task<Created<CreatedWebhookResponse>> (
            CreateWebhookRequest body, WebhookSubscriptionService service, CancellationToken ct) =>
        {
            var s = await service.CreateAsync(body.Name, body.Url, body.EventTypes ?? [], ct);
            return TypedResults.Created($"/webhooks/subscriptions/{s.Id}",
                new CreatedWebhookResponse(s.Id, s.Name, s.Url, s.EventTypes.Split(','), s.Secret));
        }).ProducesValidationProblem();

        group.MapGet("/subscriptions", async (WebhookSubscriptionService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(ct)).Select(WebhookResponse.From)));

        group.MapDelete("/subscriptions/{id:guid}", async Task<Results<NoContent, NotFound>> (
            Guid id, WebhookSubscriptionService service, CancellationToken ct) =>
            await service.DeactivateAsync(id, ct) ? TypedResults.NoContent() : TypedResults.NotFound());

        // For support: see what failed, and send it again once the partner has fixed their endpoint
        group.MapGet("/subscriptions/{id:guid}/deliveries", async (
            Guid id, WebhookDeliveryStatus? status, WebhookSubscriptionService service, CancellationToken ct) =>
            TypedResults.Ok((await service.DeliveriesAsync(id, status, ct)).Select(WebhookDeliveryResponse.From)));

        group.MapPost("/deliveries/{id:guid}/replay", async Task<Results<Accepted, NotFound>> (
            Guid id, WebhookSubscriptionService service, CancellationToken ct) =>
            await service.ReplayAsync(id, ct) ? TypedResults.Accepted((string?)null) : TypedResults.NotFound());

        return app;
    }
}
