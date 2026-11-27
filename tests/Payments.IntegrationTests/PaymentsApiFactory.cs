using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Testcontainers.MsSql;

namespace Payments.IntegrationTests;

/// <summary>
/// Runs the real API in memory against a real SQL Server in Docker (Testcontainers).
/// Only authentication is replaced; the outbox publisher is switched off so tests can inspect the outbox table.
/// </summary>
public sealed class PaymentsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .Build();

    public async ValueTask InitializeAsync() => await _sql.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await _sql.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Payments", _sql.GetConnectionString());
        builder.UseSetting("Database:EnsureCreated", "true");
        builder.UseSetting("Outbox:Enabled", "false");
        builder.UseSetting("LocalCustomers:Customers:C-1001:AccountType", "Premium");
        builder.UseSetting("LocalCustomers:Customers:C-1001:PerTransactionLimit", "100000");
        builder.UseSetting("LocalCustomers:Customers:C-2001:AccountType", "Standard");
        builder.UseSetting("LocalCustomers:Customers:C-2001:PerTransactionLimit", "25000");

        builder.ConfigureTestServices(services =>
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null));
    }
}

/// <summary>Every request is a caller with the Payments.Write and Payments.Read scopes.</summary>
internal sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity([new Claim("sub", "test"), new Claim("scp", "Payments.Write Payments.Read Webhooks.Manage")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
