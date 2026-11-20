using eShop.Assistant;
using Microsoft.Extensions.Configuration;

namespace eShop.Assistant.UnitTests;

[TestClass]
public class AssistantOptionsTests
{
    [TestMethod]
    public void Defaults_MatchSpec()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var options = configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>()!;

        Assert.AreEqual("claude-sonnet-5-5", options.Model);
        Assert.AreEqual(8, options.MaxModelCalls);
        Assert.AreEqual(30000, options.TokenBudget);
        Assert.AreEqual(1024, options.MaxOutputTokens);
        Assert.AreEqual(20, options.HistoryMessages);
        Assert.AreEqual(8000, options.ToolResultMaxChars);
        Assert.AreEqual(60, options.ModelCallTimeoutSeconds);
        Assert.AreEqual(10, options.MessagesPerMinute);
        Assert.AreEqual(300, options.ApprovalTimeoutSeconds);
        CollectionAssert.AreEqual(
            new[] { "search_catalog", "get_order", "find_orders", "find_stuck_orders", "get_buyer_summary", "cancel_order" },
            options.Roles["support"]);
        CollectionAssert.AreEqual(new[] { "search_catalog" }, options.Roles["customer"]);
        CollectionAssert.AreEqual(new[] { "cancel_order" }, options.DestructiveTools);
        Assert.IsTrue(string.IsNullOrEmpty(options.AnthropicApiKey));
    }
}
