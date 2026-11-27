namespace Payments.Api.Idempotency;

/// <summary>Per-endpoint settings, added by <c>WithIdempotency</c>.</summary>
public sealed class IdempotentEndpointOptions
{
    /// <summary>
    /// Groups keys, so the same key can be used on two different endpoints without clashing.
    /// Defaults to the HTTP method and route pattern, for example "POST /payments/".
    /// </summary>
    public string? Scope { get; set; }

    /// <summary>Reject requests without a key (400). When false, requests without a key run normally.</summary>
    public bool RequireKey { get; set; } = true;
}

/// <summary>Marks an endpoint as idempotent, for OpenAPI documents or other middleware.</summary>
public sealed record IdempotentEndpointMetadata(IdempotentEndpointOptions Options);

public static class IdempotencyEndpointExtensions
{
    /// <summary>
    /// Makes the endpoint idempotent: retries with the same Idempotency-Key get the first response,
    /// never a second execution. The store behind it is registered by AddInfrastructure.
    /// </summary>
    public static TBuilder WithIdempotency<TBuilder>(this TBuilder builder, Action<IdempotentEndpointOptions>? configure = null)
        where TBuilder : IEndpointConventionBuilder
    {
        var endpointOptions = new IdempotentEndpointOptions();
        configure?.Invoke(endpointOptions);

        builder.AddEndpointFilterFactory((context, next) => IdempotencyFilter.Create(context, next, endpointOptions));
        builder.WithMetadata(new IdempotentEndpointMetadata(endpointOptions));
        return builder;
    }
}
