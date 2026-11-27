using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Payments.Api.Auth;

public static class AuthPolicies
{
    public const string PaymentsWrite = "payments:write";
    public const string PaymentsRead = "payments:read";
    public const string WebhooksManage = "webhooks:manage";

    public const string WriteScope = "Payments.Write";
    public const string ReadScope = "Payments.Read";
    public const string WebhooksScope = "Webhooks.Manage";

    public static AuthorizationBuilder AddPaymentPolicies(this AuthorizationBuilder builder) => builder
        .AddPolicy(PaymentsWrite, p => p.RequireAuthenticatedUser().RequireAssertion(c => HasPermission(c.User, WriteScope)))
        .AddPolicy(PaymentsRead, p => p.RequireAuthenticatedUser().RequireAssertion(c =>
            HasPermission(c.User, ReadScope) || HasPermission(c.User, WriteScope)))
        .AddPolicy(WebhooksManage, p => p.RequireAuthenticatedUser().RequireAssertion(c => HasPermission(c.User, WebhooksScope)));

    // Entra ID puts delegated scopes in "scp" (space-separated) and app roles in "roles".
    // Users calling through a front end get scopes; other services (client credentials) get roles.
    private static bool HasPermission(ClaimsPrincipal user, string permission) =>
        user.FindAll("scp").SelectMany(c => c.Value.Split(' ')).Contains(permission) ||
        user.FindAll("roles").Any(c => c.Value == permission);
}
