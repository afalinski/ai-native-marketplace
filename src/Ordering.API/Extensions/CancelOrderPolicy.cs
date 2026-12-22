using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace eShop.Ordering.API.Extensions;

public static class CancelOrderPolicy
{
    public const string Name = "CancelOrder";

    // Claim types, role and audience of the tokens that Identity.API issues.
    private const string ActClaim = "act";
    private const string RoleClaim = "role";
    private const string SupportRole = "support";
    public const string OrdersAudience = "orders";

    public static bool IsSupport(ClaimsPrincipal user)
        => user.HasClaim(c => (c.Type == RoleClaim || c.Type == ClaimTypes.Role) && c.Value == SupportRole);

    public static void Configure(AuthorizationPolicyBuilder builder)
    {
        builder.RequireAuthenticatedUser();
        builder.RequireAssertion(context =>
        {
            var user = context.User;

            // The JwtBearer handler of Ordering already rejects another audience (see Extensions.cs). Checked again
            // here so that cancelling stays closed if that setting is ever lost.
            if (!HasAudience(user, OrdersAudience))
            {
                return false;
            }

            // Plain user tokens (web app, mobile client) carry no act claim: nothing more to check.
            // A delegated token (a tool acting for a user) needs the support role.
            // Whose order it is gets checked in the endpoint (OrdersApi.CancelOrderAsync).
            return !user.HasClaim(c => c.Type == ActClaim) || IsSupport(user);
        });
    }

    private static bool HasAudience(ClaimsPrincipal user, string audience)
    {
        foreach (var claim in user.FindAll("aud"))
        {
            if (claim.Value == audience)
            {
                return true;
            }

            if (claim.Value.StartsWith('['))
            {
                try
                {
                    using var doc = JsonDocument.Parse(claim.Value);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array
                        && doc.RootElement.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String && e.GetString() == audience))
                    {
                        return true;
                    }
                }
                catch (JsonException)
                {
                }
            }
        }

        return false;
    }
}
