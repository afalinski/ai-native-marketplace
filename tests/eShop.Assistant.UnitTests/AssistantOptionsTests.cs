using eShop.Assistant;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests;

// The startup-failure cases build hosts that throw; minimal-hosting factories share a global listener,
// so in parallel one test can pick up another's disposed host.
[TestClass]
[DoNotParallelize]
public class AssistantOptionsTests
{
    [TestMethod]
    public void Defaults_MatchSpec()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var options = configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>()!;

        Assert.AreEqual("claude-sonnet-5-5", options.Model);
        Assert.AreEqual(4000, options.MaxMessageChars);
        Assert.AreEqual(8, options.MaxModelCalls);
        Assert.AreEqual(30000, options.TokenBudget);
        Assert.AreEqual(1024, options.MaxOutputTokens);
        Assert.AreEqual(20, options.HistoryMessages);
        Assert.AreEqual(8000, options.ToolResultMaxChars);
        Assert.AreEqual(60, options.ModelCallTimeoutSeconds);
        Assert.AreEqual(10, options.MessagesPerMinute);
        Assert.AreEqual(300, options.ApprovalTimeoutSeconds);
        Assert.AreEqual(20, options.MaxConversationsPerUser);
        Assert.AreEqual(120, options.ConversationIdleMinutes);
        Assert.AreEqual(10, options.PreviewTimeoutSeconds);
        CollectionAssert.AreEqual(
            new[] { "search_catalog", "get_order", "find_orders", "find_stuck_orders", "get_buyer_summary", "cancel_order" },
            options.Roles["support"]);
        CollectionAssert.AreEqual(new[] { "search_catalog" }, options.Roles["customer"]);
        CollectionAssert.AreEqual(new[] { "cancel_order" }, options.DestructiveTools);
        Assert.IsTrue(string.IsNullOrEmpty(options.AnthropicApiKey));
        var preview = options.DestructivePreviews["cancel_order"];
        Assert.AreEqual("get_order", preview.Tool);
        Assert.AreEqual("order_id", preview.Arguments["order_id"]);
    }

    // A preview runs without a card, so it must never be a destructive tool.
    [TestMethod]
    [DataRow("cancel_order")]
    [DataRow("")]
    public void UnsafePreviewTool_FailsAtStart(string tool)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("Identity:Url", "http://identity.test")
            .UseSetting("Assistant:DestructivePreviews:cancel_order:Tool", tool));

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("DestructivePreviews", ex.Message);
    }

    [TestMethod]
    [DataRow("MaxMessageChars", "0")]
    [DataRow("MaxModelCalls", "0")]
    [DataRow("MaxModelCalls", "1000")]
    [DataRow("TokenBudget", "0")]
    [DataRow("MaxOutputTokens", "0")]
    [DataRow("HistoryMessages", "0")]
    [DataRow("ToolResultMaxChars", "0")]
    [DataRow("ModelCallTimeoutSeconds", "0")]
    [DataRow("MessagesPerMinute", "0")]
    [DataRow("ApprovalTimeoutSeconds", "-1")]
    [DataRow("MaxConversationsPerUser", "0")]
    [DataRow("ConversationIdleMinutes", "0")]
    [DataRow("PreviewTimeoutSeconds", "0")]
    [DataRow("PreviewTimeoutSeconds", "600")]
    public void InvalidLimit_FailsAtStart(string name, string value)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("Identity:Url", "http://identity.test")
            .UseSetting($"Assistant:{name}", value));

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(name, ex.Message);
    }
}
