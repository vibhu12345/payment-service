using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payments.Api.Contracts;
using Payments.Infrastructure.Idempotency;
using Payments.Infrastructure.Persistence;

namespace Payments.IntegrationTests;

public sealed class PaymentsApiTests(PaymentsApiFactory factory) : IClassFixture<PaymentsApiFactory>
{
    private const string ReplayHeader = "Idempotent-Replayed";
    private readonly HttpClient _client = factory.CreateClient();

    private Task<HttpResponseMessage> PostPayment(string? key, string customerId, decimal amount, string currency = "INR")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(customerId, amount, currency))
        };
        if (key is not null)
            request.Headers.Add("Idempotency-Key", key);
        return _client.SendAsync(request);
    }

    private async Task<T> InDatabase<T>(Func<PaymentsDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<PaymentsDbContext>());
    }

    private static bool IsReplay(HttpResponseMessage response) => response.Headers.Contains(ReplayHeader);

    [Fact]
    public async Task A_new_payment_returns_201_with_the_fee_and_writes_an_outbox_event()
    {
        var key = Guid.NewGuid().ToString();

        var response = await PostPayment(key, "C-1001", 1500m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(IsReplay(response));
        var body = await response.Content.ReadFromJsonAsync<PaymentResponse>();
        Assert.Equal(15.00m, body!.Fee);   // Premium: 1%

        var outboxCount = await InDatabase(db => db.OutboxMessages.CountAsync(m => m.Payload.Contains(key)));
        Assert.Equal(1, outboxCount);
    }

    [Fact]
    public async Task A_retry_with_the_same_key_replays_the_first_response()
    {
        var key = Guid.NewGuid().ToString();

        var first = await PostPayment(key, "C-2001", 1000m);
        var retry = await PostPayment(key, "C-2001", 1000m);

        // The same status, Location and body as the first response, marked as a replay
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.True(IsReplay(retry));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());

        var rows = await InDatabase(db => db.Payments.CountAsync(p => p.RequestId == key));
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task The_same_key_with_a_different_body_returns_422()
    {
        var key = Guid.NewGuid().ToString();
        await PostPayment(key, "C-1001", 100m);

        var response = await PostPayment(key, "C-1001", 999m);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Over_the_limit_returns_422_problem_details()
    {
        var response = await PostPayment(Guid.NewGuid().ToString(), "C-2001", 30_000m);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_missing_idempotency_key_returns_400()
    {
        var response = await PostPayment(key: null, "C-1001", 100m);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Parallel_requests_with_the_same_key_create_exactly_one_payment()
    {
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostPayment(key, "C-1001", 500m)));

        // One request claims the key and runs. The others find it still running (409, with Retry-After)
        // or already done (the first response replayed).
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created && !IsReplay(r));
        Assert.All(responses.Where(r => r.StatusCode == HttpStatusCode.Conflict),
            r => Assert.True(r.Headers.RetryAfter is not null, "409 must carry Retry-After"));

        var created = responses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        var bodies = await Task.WhenAll(created.Select(r => r.Content.ReadFromJsonAsync<PaymentResponse>()));
        Assert.Single(bodies.Select(b => b!.PaymentId).Distinct());

        var rows = await InDatabase(db => db.Payments.CountAsync(p => p.RequestId == key));
        Assert.Equal(1, rows);

        // A retry after the burst always gets the stored response.
        var retry = await PostPayment(key, "C-1001", 500m);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.True(IsReplay(retry));
    }

    [Fact]
    public async Task A_key_that_is_still_being_processed_returns_409_with_retry_after()
    {
        var scope = await ScopeOfAnyCompletedRequest();

        // Another request (maybe on another server) holds this key and is still running.
        var key = Guid.NewGuid().ToString();
        await AddClaim(scope, key, requestHash: "IGNORED", lockedUntil: DateTimeOffset.UtcNow.AddMinutes(5));

        var response = await PostPayment(key, "C-1001", 100m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
        var rows = await InDatabase(db => db.Payments.CountAsync(p => p.RequestId == key));
        Assert.Equal(0, rows);
    }

    [Fact]
    public async Task A_claim_left_by_a_crashed_request_is_taken_over_after_the_timeout()
    {
        // Learn the scope and the hash for this body from a normal request with another key.
        var probeKey = Guid.NewGuid().ToString();
        await PostPayment(probeKey, "C-1001", 321m);
        var probe = await InDatabase(db => db.Set<IdempotencyKey>().AsNoTracking().FirstAsync(k => k.Key == probeKey));

        // A request claimed this key with the same body, then its server crashed: the claim has expired.
        var key = Guid.NewGuid().ToString();
        await AddClaim(probe.Scope, key, probe.RequestHash, lockedUntil: DateTimeOffset.UtcNow.AddMinutes(-1));

        var response = await PostPayment(key, "C-1001", 321m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(IsReplay(response));
    }

    [Fact]
    public async Task A_rejected_request_leaves_no_idempotency_key_behind()
    {
        var key = Guid.NewGuid().ToString();

        await PostPayment(key, "C-2001", 30_000m);   // over the limit: 422

        var keys = await InDatabase(db => db.Set<IdempotencyKey>().CountAsync(k => k.Key == key));
        Assert.Equal(0, keys);
    }

    [Fact]
    public async Task A_payment_can_be_read_back_by_its_key()
    {
        var key = Guid.NewGuid().ToString();
        await PostPayment(key, "C-1001", 250m);

        var response = await _client.GetAsync($"/payments/{key}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_webhook_subscription_returns_its_secret_once()
    {
        var created = await _client.PostAsJsonAsync("/webhooks/subscriptions",
            new { name = "ledger-partner", url = "https://partner.example.com/hooks", eventTypes = new[] { "PaymentProcessed" } });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Contains("whsec_", await created.Content.ReadAsStringAsync());

        var list = await _client.GetStringAsync("/webhooks/subscriptions");
        Assert.Contains("ledger-partner", list);
        Assert.DoesNotContain("whsec_", list);   // never shown again
    }

    [Theory]
    [InlineData("http://partner.example.com/hooks")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://localhost/hooks")]
    public async Task Unsafe_webhook_urls_are_refused(string url)
    {
        var response = await _client.PostAsJsonAsync("/webhooks/subscriptions",
            new { name = "bad", url, eventTypes = new[] { "PaymentProcessed" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<string> ScopeOfAnyCompletedRequest()
    {
        var key = Guid.NewGuid().ToString();
        await PostPayment(key, "C-1001", 10m);
        return await InDatabase(db => db.Set<IdempotencyKey>().Where(k => k.Key == key).Select(k => k.Scope).FirstAsync());
    }

    private Task<int> AddClaim(string scope, string key, string requestHash, DateTimeOffset lockedUntil) =>
        InDatabase(db =>
        {
            db.Set<IdempotencyKey>().Add(new IdempotencyKey
            {
                Scope = scope,
                Key = key,
                RequestHash = requestHash.PadRight(64, '0')[..64],
                Status = IdempotencyStatus.Processing,
                CreatedAt = DateTimeOffset.UtcNow,
                LockedUntil = lockedUntil
            });
            return db.SaveChangesAsync();
        });
}
