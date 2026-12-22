using eShop.Identity.API;
using eShop.Identity.API.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace eShop.Identity.UnitTests;

[TestClass]
public class UsersSeedTests
{
    [TestMethod]
    public async Task CreatesSupportRoleAndUser()
    {
        var (userManager, roleManager) = CreateManagers();

        await RunSeedAsync(userManager, roleManager);

        await roleManager.Received(1).CreateAsync(Arg.Is<IdentityRole>(r => r.Name == "support"));
        await userManager.Received(1).CreateAsync(
            Arg.Is<ApplicationUser>(u => u.UserName == "support" && u.Email == "support@eshop.local"), "Pass123$");
        await userManager.Received(1).AddToRoleAsync(Arg.Is<ApplicationUser>(u => u.UserName == "support"), "support");
    }

    // The role can cancel any order and the password is public, so it exists on developer machines only.
    [TestMethod]
    [DataRow("Production")]
    [DataRow("Staging")]
    public async Task OutsideDevelopment_NoSupportRoleOrUser(string environment)
    {
        var (userManager, roleManager) = CreateManagers();

        await RunSeedAsync(userManager, roleManager, environment);

        await roleManager.DidNotReceive().CreateAsync(Arg.Any<IdentityRole>());
        await userManager.DidNotReceive().CreateAsync(Arg.Is<ApplicationUser>(u => u.UserName == "support"), Arg.Any<string>());
        await userManager.DidNotReceive().AddToRoleAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>());
        // The upstream users are seeded as before.
        await userManager.Received(1).CreateAsync(Arg.Is<ApplicationUser>(u => u.UserName == "alice"), "Pass123$");
        await userManager.Received(1).CreateAsync(Arg.Is<ApplicationUser>(u => u.UserName == "bob"), "Pass123$");
    }

    [TestMethod]
    public async Task AliceGetsNoRole()
    {
        var (userManager, roleManager) = CreateManagers();

        await RunSeedAsync(userManager, roleManager);

        await userManager.DidNotReceive().AddToRoleAsync(Arg.Is<ApplicationUser>(u => u.UserName == "alice"), Arg.Any<string>());
        await userManager.DidNotReceive().AddToRoleAsync(Arg.Is<ApplicationUser>(u => u.UserName == "bob"), Arg.Any<string>());
        await userManager.Received(1).AddToRoleAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>());
    }

    [TestMethod]
    public async Task SecondRun_IsIdempotent()
    {
        var (userManager, roleManager) = CreateManagers();
        var existing = new Dictionary<string, ApplicationUser>();
        userManager.CreateAsync(Arg.Do<ApplicationUser>(u => existing[u.UserName] = u), Arg.Any<string>())
            .Returns(IdentityResult.Success);
        userManager.FindByNameAsync(Arg.Any<string>())
            .Returns(call => Task.FromResult(existing.GetValueOrDefault(call.Arg<string>())));
        roleManager.CreateAsync(Arg.Any<IdentityRole>()).Returns(IdentityResult.Success);

        await RunSeedAsync(userManager, roleManager);

        roleManager.RoleExistsAsync("support").Returns(true);
        userManager.IsInRoleAsync(Arg.Any<ApplicationUser>(), "support").Returns(true);
        userManager.ClearReceivedCalls();
        roleManager.ClearReceivedCalls();

        await RunSeedAsync(userManager, roleManager);

        await userManager.DidNotReceive().CreateAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>());
        await userManager.DidNotReceive().AddToRoleAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>());
        await roleManager.DidNotReceive().CreateAsync(Arg.Any<IdentityRole>());
    }

    [TestMethod]
    public async Task ExistingSupportUserWithoutRole_GetsRole()
    {
        var (userManager, roleManager) = CreateManagers();
        var support = new ApplicationUser { UserName = "support" };
        userManager.FindByNameAsync("support").Returns(support);

        await RunSeedAsync(userManager, roleManager);

        await userManager.DidNotReceive().CreateAsync(Arg.Is<ApplicationUser>(u => u.UserName == "support"), Arg.Any<string>());
        await userManager.Received(1).AddToRoleAsync(support, "support");
    }

    private static (UserManager<ApplicationUser>, RoleManager<IdentityRole>) CreateManagers()
    {
        var userManager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.FindByNameAsync(Arg.Any<string>()).Returns(Task.FromResult<ApplicationUser>(null));
        userManager.CreateAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>()).Returns(IdentityResult.Success);
        userManager.IsInRoleAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>()).Returns(false);
        userManager.AddToRoleAsync(Arg.Any<ApplicationUser>(), Arg.Any<string>()).Returns(IdentityResult.Success);

        var roleManager = Substitute.For<RoleManager<IdentityRole>>(
            Substitute.For<IRoleStore<IdentityRole>>(), null, null, null, null);
        roleManager.RoleExistsAsync(Arg.Any<string>()).Returns(false);
        roleManager.CreateAsync(Arg.Any<IdentityRole>()).Returns(IdentityResult.Success);
        return (userManager, roleManager);
    }

    // The seed never reads the DbContext, so null is passed.
    private static Task RunSeedAsync(
        UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager, string environment = "Development")
    {
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        return new UsersSeed(NullLogger<UsersSeed>.Instance, userManager, roleManager, host).SeedAsync(null!);
    }
}
