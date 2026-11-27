using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payments.Application.Idempotency;

namespace Payments.Api.Idempotency;

/// <summary>
/// Makes a minimal API endpoint safe to retry:
/// <list type="number">
/// <item>Read the Idempotency-Key header (400 if it is required and missing).</item>
/// <item>Claim scope + key in the database, committed before the endpoint runs.</item>
/// <item>If the key is taken: replay the stored response, return 409 (still running), or 422 (different request).</item>
/// <item>Run the endpoint and capture its response.</item>
/// <item>Status below 500: store the response and mark the key completed. Status 500+ or an exception: release the key.</item>
/// </list>
/// </summary>
internal static class IdempotencyFilter
{
    public static EndpointFilterDelegate Create(
        EndpointFilterFactoryContext factoryContext,
        EndpointFilterDelegate next,
        IdempotentEndpointOptions endpointOptions)
    {
        // Work out once, at startup, which handler arguments describe the request.
        // Services, the cancellation token, HttpContext and the key header itself are left out of the hash.
        var isService = factoryContext.ApplicationServices.GetService<IServiceProviderIsService>();
        var headerName = factoryContext.ApplicationServices.GetRequiredService<IOptions<IdempotencyOptions>>().Value.HeaderName;
        var hashedArguments = factoryContext.MethodInfo.GetParameters()
            .Select((parameter, index) => (parameter, index))
            .Where(p => IsRequestData(p.parameter, isService, headerName))
            .Select(p => p.index)
            .ToArray();

        return invocation => InvokeAsync(invocation, next, endpointOptions, hashedArguments);
    }

    private static bool IsRequestData(ParameterInfo parameter, IServiceProviderIsService? isService, string headerName)
    {
        var type = parameter.ParameterType;
        if (type == typeof(CancellationToken) || typeof(HttpContext).IsAssignableFrom(type) ||
            type == typeof(HttpRequest) || type == typeof(HttpResponse) || type == typeof(ClaimsPrincipal))
            return false;
        if (parameter.GetCustomAttribute<FromServicesAttribute>() is not null)
            return false;
        if (parameter.GetCustomAttribute<FromHeaderAttribute>() is { } header &&
            string.Equals(header.Name ?? parameter.Name, headerName, StringComparison.OrdinalIgnoreCase))
            return false;
        return isService?.IsService(type) != true;
    }

    private static async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext invocation,
        EndpointFilterDelegate next,
        IdempotentEndpointOptions endpointOptions,
        int[] hashedArguments)
    {
        var http = invocation.HttpContext;
        var services = http.RequestServices;
        var options = services.GetRequiredService<IOptions<IdempotencyOptions>>().Value;
        var store = services.GetRequiredService<IIdempotencyStore>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(IdempotencyFilter).FullName!);

        // 1. The key
        var key = http.Request.Headers[options.HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return endpointOptions.RequireKey
                ? TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    { [options.HeaderName] = [$"The {options.HeaderName} header is required."] })
                : await next(invocation);
        }
        if (key.Length > options.MaxKeyLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { [options.HeaderName] = [$"The {options.HeaderName} header must be at most {options.MaxKeyLength} characters."] });
        }

        var scope = BuildScope(http, endpointOptions);
        var requestHash = HashArguments(invocation, hashedArguments);

        // 2. Claim it
        var claim = await store.TryClaimAsync(scope, key, requestHash, http.RequestAborted);
        switch (claim.Outcome)
        {
            case ClaimOutcome.Completed:
                logger.LogInformation("Idempotency key {Key} in {Scope} already used; replaying the stored response", key, scope);
                return new StoredResponseResult(claim.Response!);

            case ClaimOutcome.InProgress:
                http.Response.Headers.RetryAfter = options.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "A request with this idempotency key is still being processed.",
                    detail: $"Retry after {options.RetryAfterSeconds} second(s) to get its result.");

            case ClaimOutcome.Mismatch:
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "Idempotency key reused with a different request.",
                    detail: $"The key '{key}' was already used with a different request.");
        }

        // 3. This request owns the key: run the endpoint and capture what it writes.
        StoredResponse response;
        try
        {
            var result = await next(invocation);
            response = await CaptureAsync(http, result);
        }
        catch
        {
            // Unhandled errors become a 4xx or 5xx later, in the exception handler. Either way the work
            // did not finish, so release the key and let the client retry with it.
            await store.ReleaseAsync(scope, key, CancellationToken.None);
            throw;
        }

        // 4. Remember the answer, or forget the key after a server error.
        try
        {
            if (response.StatusCode >= 500)
                await store.ReleaseAsync(scope, key, CancellationToken.None);
            else
                await store.CompleteAsync(scope, key, response, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The endpoint's own work is already committed. If storing the response fails, the claim simply
            // expires; a later retry runs the endpoint again and the resource's unique index stops a duplicate.
            logger.LogWarning(ex, "Could not store the response for idempotency key {Key} in {Scope}", key, scope);
        }

        return Results.Empty;   // the response has already been written
    }

    /// <summary>Runs the endpoint's result into a buffer, copies it to the client, and returns what was written.</summary>
    private static async Task<StoredResponse> CaptureAsync(HttpContext http, object? result)
    {
        var asResult = result switch
        {
            IResult r => r,
            string text => Results.Text(text),
            null => Results.Empty,
            _ => Results.Json(result)
        };

        var original = http.Response.Body;
        await using var buffer = new MemoryStream();
        http.Response.Body = buffer;
        try
        {
            await asResult.ExecuteAsync(http);
        }
        finally
        {
            http.Response.Body = original;
        }

        var body = buffer.ToArray();
        await original.WriteAsync(body, http.RequestAborted);

        return new StoredResponse(
            http.Response.StatusCode,
            http.Response.ContentType,
            http.Response.Headers.Location.ToString() is { Length: > 0 } location ? location : null,
            body);
    }

    /// <summary>
    /// Keys are scoped to the endpoint and to the caller, so two clients that pick the same key never collide.
    /// Format: "{METHOD} {route}|{caller}".
    /// </summary>
    internal static string BuildScope(HttpContext http, IdempotentEndpointOptions endpointOptions)
    {
        var endpoint = endpointOptions.Scope
            ?? $"{http.Request.Method} {(http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value}";

        var user = http.User;
        var caller = user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? user.FindFirst("azp")?.Value       // app-only tokens (client credentials) in Entra ID
            ?? user.FindFirst("appid")?.Value
            ?? "anonymous";

        return $"{endpoint}|{caller}";
    }

    private static string HashArguments(EndpointFilterInvocationContext invocation, int[] indexes)
    {
        var values = indexes.Select(i => invocation.Arguments[i]).ToArray();
        var json = JsonSerializer.SerializeToUtf8Bytes(values, JsonSerializerOptions.Web);
        return Convert.ToHexString(SHA256.HashData(json));
    }
}
