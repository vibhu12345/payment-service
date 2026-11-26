using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payments.Api.Contracts;
using Payments.Infrastructure.Persistence;

namespace Payments.IntegrationTests;

public sealed class PaymentsApiTests(PaymentsApiFactory factory) : IClassFixture<PaymentsApiFactory>
{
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

    [Fact]
    public async Task A_new_payment_returns_201_with_the_fee_and_writes_an_outbox_event()
    {
        var key = Guid.NewGuid().ToString();

        var response = await PostPayment(key, "C-1001", 1500m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PaymentResponse>();
        Assert.Equal(15.00m, body!.Fee);   // Premium: 1%

        var outboxCount = await InDatabase(db => db.OutboxMessages.CountAsync(m => m.Payload.Contains(key)));
        Assert.Equal(1, outboxCount);
    }

    [Fact]
    public async Task A_retry_with_the_same_key_returns_200_and_the_same_payment()
    {
        var key = Guid.NewGuid().ToString();

        var first = await (await PostPayment(key, "C-2001", 1000m)).Content.ReadFromJsonAsync<PaymentResponse>();
        var retry = await PostPayment(key, "C-2001", 1000m);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var second = await retry.Content.ReadFromJsonAsync<PaymentResponse>();
        Assert.Equal(first!.PaymentId, second!.PaymentId);
        Assert.Equal(20.00m, second.Fee);  // Standard: 2%
    }

    [Fact]
    public async Task The_same_key_with_a_different_body_returns_409()
    {
        var key = Guid.NewGuid().ToString();
        await PostPayment(key, "C-1001", 100m);

        var response = await PostPayment(key, "C-1001", 999m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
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

        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, $"Unexpected {(int)r.StatusCode}"));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);

        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<PaymentResponse>()));
        Assert.Single(bodies.Select(b => b!.PaymentId).Distinct());

        var rows = await InDatabase(db => db.Payments.CountAsync(p => p.RequestId == key));
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task A_payment_can_be_read_back_by_its_key()
    {
        var key = Guid.NewGuid().ToString();
        await PostPayment(key, "C-1001", 250m);

        var response = await _client.GetAsync($"/payments/{key}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
