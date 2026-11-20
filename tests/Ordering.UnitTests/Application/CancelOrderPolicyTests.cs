using System.Security.Claims;
using eShop.Ordering.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace eShop.Ordering.UnitTests.Application;

[TestClass]
public class CancelOrderPolicyTests
{
    private const string Act = """{"client_id":"eshop-mcp"}""";

    [TestMethod]
    public async Task NoAct_Passes()
    {
        Assert.IsTrue(await Evaluate(new Claim("sub", "u1")));
    }

    [TestMethod]
    public async Task Act_WithSupportAndOrdersAudience_Passes()
    {
        Assert.IsTrue(await Evaluate(new Claim("sub", "u1"), new Claim("act", Act), new Claim("role", "support"), new Claim("aud", "orders")));
    }

    [TestMethod]
    public async Task Act_WithMappedRoleClaimAndSeveralAudiences_Passes()
    {
        Assert.IsTrue(await Evaluate(new Claim("act", Act), new Claim(ClaimTypes.Role, "support"), new Claim("aud", "basket"), new Claim("aud", "orders")));
    }

    [TestMethod]
    public async Task Act_WithJsonArrayAudience_Passes()
    {
        Assert.IsTrue(await Evaluate(new Claim("act", Act), new Claim("role", "support"), new Claim("aud", """["basket","orders"]""")));
    }

    [TestMethod]
    public async Task Act_WithoutRole_Fails()
    {
        Assert.IsFalse(await Evaluate(new Claim("act", Act), new Claim("aud", "orders")));
    }

    [TestMethod]
    public async Task Act_WithOtherAudience_Fails()
    {
        Assert.IsFalse(await Evaluate(new Claim("act", Act), new Claim("role", "support"), new Claim("aud", "basket")));
    }

    private static async Task<bool> Evaluate(params Claim[] claims)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy(CancelOrderPolicy.Name, CancelOrderPolicy.Configure));
        using var provider = services.BuildServiceProvider();
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        var result = await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, null, CancelOrderPolicy.Name);
        return result.Succeeded;
    }
}
