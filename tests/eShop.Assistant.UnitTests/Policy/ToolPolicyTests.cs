using System.Linq;
using System.Security.Claims;
using eShop.Assistant;
using eShop.Assistant.Policy;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Policy;

[TestClass]
public class ToolPolicyTests
{
    private static readonly string[] SupportTools =
        ["search_catalog", "get_order", "find_orders", "find_stuck_orders", "get_buyer_summary", "cancel_order"];

    private static ToolPolicy CreatePolicy() => new(Options.Create(new AssistantOptions
    {
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = SupportTools,
            ["customer"] = ["search_catalog"],
        },
        DestructiveTools = ["cancel_order"],
    }));

    [TestMethod]
    public void Support_GetsSixTools()
    {
        CollectionAssert.AreEqual(SupportTools, CreatePolicy().AllowedTools("support").ToArray());
    }

    [TestMethod]
    public void Customer_GetsSearchCatalogOnly()
    {
        CollectionAssert.AreEqual(new[] { "search_catalog" }, CreatePolicy().AllowedTools("customer").ToArray());
    }

    [TestMethod]
    public void UnknownRole_GetsNothing()
    {
        Assert.IsEmpty(CreatePolicy().AllowedTools("admin"));
    }

    [TestMethod]
    public void CancelOrder_NeedsApprovalForSupport()
    {
        var policy = CreatePolicy();
        Assert.AreEqual(PolicyDecision.NeedsApproval, policy.Check("support", "cancel_order"));
        Assert.AreEqual(PolicyDecision.Allowed, policy.Check("support", "get_order"));
    }

    [TestMethod]
    public void CancelOrder_DeniedForCustomer()
    {
        Assert.AreEqual(PolicyDecision.Denied, CreatePolicy().Check("customer", "cancel_order"));
    }

    [TestMethod]
    public void UnknownTool_DeniedForSupport()
    {
        Assert.AreEqual(PolicyDecision.Denied, CreatePolicy().Check("support", "drop_database"));
    }

    [TestMethod]
    public void RoleOf_ReadsBothClaimTypes()
    {
        var policy = CreatePolicy();

        var shortClaim = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", "support")], "test"));
        var longClaim = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "support")], "test"));
        var none = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "alice")], "test"));

        Assert.AreEqual("support", policy.RoleOf(shortClaim));
        Assert.AreEqual("support", policy.RoleOf(longClaim));
        Assert.AreEqual("customer", policy.RoleOf(none));
    }
}
