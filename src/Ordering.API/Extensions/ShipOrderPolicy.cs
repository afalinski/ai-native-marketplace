using Microsoft.AspNetCore.Authorization;

namespace eShop.Ordering.API.Extensions;

public static class ShipOrderPolicy
{
    public const string Name = "ShipOrder";

    // A delegated token (act claim) was exchanged for a tool that acts for a user. The only such tool, the MCP
    // server, cancels orders and nothing else, so no delegated token ships. Plain tokens: as upstream.
    public static void Configure(AuthorizationPolicyBuilder builder)
    {
        builder.RequireAuthenticatedUser();
        builder.RequireAssertion(context => !context.User.HasClaim(c => c.Type == "act"));
    }
}
