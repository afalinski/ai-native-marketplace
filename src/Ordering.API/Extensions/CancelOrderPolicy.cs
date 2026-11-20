using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace eShop.Ordering.API.Extensions;

public static class CancelOrderPolicy
{
    public const string Name = "CancelOrder";

    public static void Configure(AuthorizationPolicyBuilder builder)
    {
        builder.RequireAuthenticatedUser();
        builder.RequireAssertion(context =>
        {
            var user = context.User;

            // Plain user tokens (mobile client) carry no act claim: no extra rule.
            if (!user.HasClaim(c => c.Type == "act"))
            {
                return true;
            }

            var isSupport = user.HasClaim(c => (c.Type == "role" || c.Type == ClaimTypes.Role) && c.Value == "support");
            return isSupport && HasAudience(user, "orders");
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
