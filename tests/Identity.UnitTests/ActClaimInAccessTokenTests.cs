using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Validation;
using eShop.Identity.API.Configuration;
using eShop.Identity.API.Models;
using eShop.Identity.API.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace eShop.Identity.UnitTests;

/// <summary>
/// The claims of an access token, built by Duende's own claims service with the real ProfileService.
/// The subject is the one Duende makes from the grant validator's result.
/// </summary>
[TestClass]
public class ActClaimInAccessTokenTests
{
    private static readonly IConfiguration NoSettings = new ConfigurationBuilder().Build();

    private const string ActValue = "{\"client_id\":\"eshop-assistant\"}";

    [TestMethod]
    public async Task ExchangedToken_HasActRoleAndSub()
    {
        var claims = await AccessTokenClaimsAsync(Config.TokenExchangeGrantType);

        var act = claims.Single(c => c.Type == "act");
        Assert.AreEqual(ActValue, act.Value);
        Assert.AreEqual(IdentityServerConstants.ClaimValueTypes.Json, act.ValueType);
        Assert.AreEqual("support", claims.Single(c => c.Type == "role").Value);
        Assert.AreEqual("user-1", claims.Single(c => c.Type == "sub").Value);
    }

    [TestMethod]
    public async Task NormalLoginToken_HasNoAct()
    {
        var claims = await AccessTokenClaimsAsync("pwd");

        Assert.IsFalse(claims.Any(c => c.Type == "act"));
        Assert.AreEqual("user-1", claims.Single(c => c.Type == "sub").Value);
    }

    private static async Task<List<Claim>> AccessTokenClaimsAsync(string authenticationMethod)
    {
        var user = new ApplicationUser { Id = "user-1", UserName = "u" };
        var userManager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.FindByIdAsync("user-1").Returns(user);
        userManager.GetRolesAsync(user).Returns(["support"]);

        var subject = new GrantValidationResult(
            "user-1", authenticationMethod,
            [new Claim(JwtClaimTypes.Actor, ActValue, IdentityServerConstants.ClaimValueTypes.Json)]).Subject;

        var api = Config.GetApis(NoSettings).Single(a => a.Name == "orders");
        var scope = Config.GetApiScopes(NoSettings).Single(s => s.Name == "orders");
        var resources = new ResourceValidationResult(new Resources([], [api], [scope]))
        {
            ParsedScopes = [new ParsedScopeValue("orders")],
        };
        var request = new ValidatedRequest { Options = new IdentityServerOptions() };
        request.SetClient(new Client { ClientId = "eshop-mcp" });

        var service = new DefaultClaimsService(new ProfileService(userManager), NullLogger<DefaultClaimsService>.Instance);

        return (await service.GetAccessTokenClaimsAsync(subject, resources, request)).ToList();
    }
}
