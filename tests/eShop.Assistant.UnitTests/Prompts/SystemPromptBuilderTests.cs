using System.Linq;
using eShop.Assistant.Prompts;

namespace eShop.Assistant.UnitTests.Prompts;

[TestClass]
public class SystemPromptBuilderTests
{
    private static readonly string[] SupportTools =
        ["search_catalog", "get_order", "find_orders", "find_stuck_orders", "get_buyer_summary", "cancel_order"];

    [TestMethod]
    public void SystemPrompt_Customer_HasRoleAndOnlySearchCatalog()
    {
        var prompt = new SystemPromptBuilder().Build("customer", ["search_catalog"]);

        Assert.Contains("customer", prompt);
        Assert.Contains("search_catalog", prompt);
        Assert.DoesNotContain("cancel_order", prompt);
        Assert.DoesNotContain("find_stuck_orders", prompt);
        Assert.DoesNotContain("{{", prompt);
    }

    [TestMethod]
    public void SystemPrompt_Support_HasAllSixTools()
    {
        var prompt = new SystemPromptBuilder().Build("support", SupportTools);

        foreach (var tool in SupportTools)
        {
            Assert.Contains(tool, prompt);
        }
        Assert.Contains("Call `cancel_order` directly", prompt);
        Assert.DoesNotContain("{{", prompt);
    }

    [TestMethod]
    public void SystemPrompt_LeftoverPlaceholder_Throws()
    {
        var builder = new SystemPromptBuilder("Role {{role}} and {{unknown}}");

        Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build("customer", ["search_catalog"]));
    }

    [TestMethod]
    public void SystemPrompt_Template_IsEmbeddedResource()
    {
        var names = typeof(SystemPromptBuilder).Assembly.GetManifestResourceNames();

        Assert.IsTrue(names.Any(n => n.EndsWith("system.md", StringComparison.Ordinal)));
        Assert.IsNotEmpty(new SystemPromptBuilder().Build("customer", ["search_catalog"]));
    }
}
