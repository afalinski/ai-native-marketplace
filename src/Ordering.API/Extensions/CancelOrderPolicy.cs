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
    private const string OrdersAudience = "orders";

    public static void Configure(AuthorizationPolicyBuilder builder)
    {
        builder.RequireAuthenticatedUser();
        builder.RequireAssertion(context =>
        {
            var user = context.User;

            // The shared authentication setup does not validate the audience, so it is checked here: a token that
            // Identity.API issued for another API (the assistant SPA, the MCP server) cannot cancel an order.
            if (!HasAudience(user, OrdersAudience))
            {
                return false;
            }

            // Plain user tokens (web app, mobile client) carry no act claim: nothing more to check.
            // A delegated token acts for someone else's order, so it needs the support role.
            return !user.HasClaim(c => c.Type == ActClaim)
                || user.HasClaim(c => (c.Type == RoleClaim || c.Type == ClaimTypes.Role) && c.Value == SupportRole);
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
