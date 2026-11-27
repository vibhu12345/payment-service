using Payments.Application.Idempotency;

namespace Payments.Api.Idempotency;

/// <summary>Writes a stored response again, byte for byte, with a header that says it is a replay.</summary>
internal sealed class StoredResponseResult(StoredResponse response) : IResult
{
    public const string ReplayHeader = "Idempotent-Replayed";

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var http = httpContext.Response;
        http.StatusCode = response.StatusCode;
        if (response.ContentType is not null)
            http.ContentType = response.ContentType;
        if (response.Location is not null)
            http.Headers.Location = response.Location;
        http.Headers[ReplayHeader] = "true";

        await http.Body.WriteAsync(response.Body, httpContext.RequestAborted);
    }
}
