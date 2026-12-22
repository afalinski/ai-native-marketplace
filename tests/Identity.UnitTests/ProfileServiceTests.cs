using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using eShop.Identity.API.Models;
using eShop.Identity.API.Services;
using Microsoft.AspNetCore.Identity;
using NSubstitute;

namespace eShop.Identity.UnitTests;

[TestClass]
public class ProfileServiceTests
{
    private const string ExchangeGrant = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string ActValue = "{\"sub\":\"eshop-assistant\"}";

    [TestMethod]
    public async Task SupportUser_GetsRoleClaim()
    {
        var context = await GetProfileAsync(["support"], CreateSubject());

        var roles = context.IssuedClaims.Where(c => c.Type == JwtClaimTypes.Role).Select(c => c.Value).ToList();
        CollectionAssert.AreEqual(new[] { "support" }, roles);
    }

    [TestMethod]
    public async Task UserWithoutRole_GetsNoRoleClaim()
    {
        var context = await GetProfileAsync([], CreateSubject());

        Assert.IsFalse(context.IssuedClaims.Any(c => c.Type == JwtClaimTypes.Role));
    }

    [TestMethod]
    public async Task ExchangeSubject_GetsActClaim()
    {
        var subject = CreateSubject(
            new Claim(JwtClaimTypes.AuthenticationMethod, ExchangeGrant),
            new Claim("act", ActValue, IdentityServerConstants.ClaimValueTypes.Json));

        var context = await GetProfileAsync([], subject);

        var act = context.IssuedClaims.Single(c => c.Type == "act");
        Assert.AreEqual(ActValue, act.Value);
        Assert.AreEqual(IdentityServerConstants.ClaimValueTypes.Json, act.ValueType);
    }

    [TestMethod]
    public async Task NormalLogin_HasNoActClaim()
    {
        var subject = CreateSubject(
            new Claim(JwtClaimTypes.AuthenticationMethod, "pwd"),
            new Claim("act", ActValue, IdentityServerConstants.ClaimValueTypes.Json));

        var context = await GetProfileAsync([], subject);

        Assert.IsFalse(context.IssuedClaims.Any(c => c.Type == "act"));
    }

    private static ClaimsPrincipal CreateSubject(params Claim[] extra) =>
        new(new ClaimsIdentity([new Claim("sub", "user-1"), .. extra], "test"));

    private static async Task<ProfileDataRequestContext> GetProfileAsync(string[] roles, ClaimsPrincipal subject)
    {
        var user = new ApplicationUser { Id = "user-1", UserName = "u" };
        var userManager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.FindByIdAsync("user-1").Returns(user);
        userManager.GetRolesAsync(user).Returns(roles);

        var context = new ProfileDataRequestContext { Subject = subject };
        await new ProfileService(userManager).GetProfileDataAsync(context);
        return context;
    }
}
