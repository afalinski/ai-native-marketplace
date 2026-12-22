#nullable enable
using System.Linq;
using eShop.Assistant;
using eShop.Assistant.Chat;
using eShop.Assistant.Policy;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Chat;

[TestClass]
public class UserToolsetTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly ToolPolicy Policy = new(Options.Create(new AssistantOptions
    {
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = ["search_catalog", "get_order", "cancel_order"],
            ["customer"] = ["search_catalog"],
        },
    }));

    private sealed class Wrapped(AIFunction inner) : DelegatingAIFunction(inner);

    private async Task<UserToolset> BuildAsync(string role, params string[] listed)
    {
        var tools = listed.Select(name => AIFunctionFactory.Create(() => "ok", name)).ToArray();
        return await UserToolset.BuildAsync(
            new ChatServiceTests.FakeTools(tools), ChatServiceTests.User("u1"), Policy, role,
            tool => new Wrapped(tool), TestContext.CancellationToken);
    }

    private static string[] Names(IEnumerable<AITool> tools) => tools.Select(t => t.Name).Order().ToArray();

    [TestMethod]
    public async Task ListedToolOfTheRole_IsAllowed_AndTheRestIsHidden()
    {
        var toolset = await BuildAsync("customer", "search_catalog", "cancel_order", "delete_all");

        CollectionAssert.AreEqual(new[] { "search_catalog" }, Names(toolset.Allowed));
        CollectionAssert.AreEqual(new[] { "search_catalog" }, toolset.AllowedNames.ToArray());
        // "get_order" is known to the policy but not listed by the server.
        CollectionAssert.AreEqual(new[] { "cancel_order", "delete_all", "get_order" }, Names(toolset.Hidden));
    }

    [TestMethod]
    public async Task UnlistedToolOfTheRole_IsHidden_NotAdvertised()
    {
        var toolset = await BuildAsync("support", "search_catalog");

        CollectionAssert.AreEqual(new[] { "search_catalog" }, toolset.AllowedNames.ToArray());
        CollectionAssert.AreEqual(new[] { "cancel_order", "get_order" }, Names(toolset.Hidden));
    }

    [TestMethod]
    public async Task EveryTool_IsWrapped()
    {
        var toolset = await BuildAsync("customer", "search_catalog", "cancel_order");

        Assert.IsTrue(toolset.Allowed.Concat(toolset.Hidden).All(t => t is Wrapped));
    }
}
