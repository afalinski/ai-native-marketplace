using eShop.Assistant;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests;

// Invalid limits are checked on the options themselves, the way Program registers them
// (Bind, ValidateDataAnnotations, ValidateOnStart). A host that fails during start-up is not a reliable
// test subject: under WebApplicationFactory it sometimes surfaces as ObjectDisposedException instead of
// the validation error. One test still proves that Program stops on an invalid value.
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
        var ex = Assert.Throws<OptionsValidationException>(() => Validate("Assistant:DestructivePreviews:cancel_order:Tool", tool));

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
        var ex = Assert.Throws<OptionsValidationException>(() => Validate($"Assistant:{name}", value));

        Assert.Contains(name, ex.Message);
    }

    [TestMethod]
    public void InvalidLimit_StopsTheHost()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("Identity:Url", "http://identity.test")
            .UseSetting("Assistant:MaxModelCalls", "0"));

        // The exact exception type depends on how the test host tears down; that the host does not start is the point.
        Assert.Throws<Exception>(() => factory.CreateClient());
    }

    private static AssistantOptions Validate(string key, string value)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(path, optional: false)
            .AddInMemoryCollection(new Dictionary<string, string> { [key] = value })
            .Build();
        var services = new ServiceCollection();
        services.AddOptions<AssistantOptions>()
            .Bind(configuration.GetSection(AssistantOptions.Section))
            .ValidateDataAnnotations();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<AssistantOptions>>().Value;
    }
}
