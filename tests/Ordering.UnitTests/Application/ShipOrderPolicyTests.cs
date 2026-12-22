using System.Security.Claims;
using eShop.Ordering.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace eShop.Ordering.UnitTests.Application;

[TestClass]
public class ShipOrderPolicyTests
{
    // As upstream: any signed-in user with a plain token.
    [TestMethod]
    public async Task NoAct_Passes()
    {
        Assert.IsTrue(await Evaluate(new Claim("sub", "u1")));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("support")]
    public async Task Act_Fails(string role)
    {
        var claims = new List<Claim> { new("sub", "u1"), new("act", """{"client_id":"eshop-mcp"}""") };
        if (role is not null)
        {
            claims.Add(new Claim("role", role));
        }

        Assert.IsFalse(await Evaluate([.. claims]));
    }

    private static async Task<bool> Evaluate(params Claim[] claims)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy(ShipOrderPolicy.Name, ShipOrderPolicy.Configure));
        using var provider = services.BuildServiceProvider();
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        var result = await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, null, ShipOrderPolicy.Name);
        return result.Succeeded;
    }
}
