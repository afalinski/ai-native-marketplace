#nullable enable
using System.Linq;
using System.Security.Claims;
using eShop.Assistant;
using eShop.Assistant.Chat;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Chat;

[TestClass]
public class ChatServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class ListSink : IChatEventSink
    {
        public List<ChatEvent> Events { get; } = [];

        public ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
        {
            Events.Add(e);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeTools(params AIFunction[] tools) : IToolSource
    {
        public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AIFunction>>(tools);
    }

    private static readonly AssistantOptions Opts = new()
    {
        Model = "m",
        MaxModelCalls = 8,
        TokenBudget = 30_000,
        MaxOutputTokens = 1024,
        HistoryMessages = 20,
        ToolResultMaxChars = 8000,
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = ["search_catalog", "cancel_order"],
            ["customer"] = ["search_catalog"],
        },
        DestructiveTools = ["cancel_order"],
    };

    private static ClaimsPrincipal User(string sub, bool support = false)
    {
        var claims = new List<Claim> { new("sub", sub) };
        if (support)
        {
            claims.Add(new Claim("role", "support"));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static AIFunction Tool(string name, Action? onCall = null) =>
        AIFunctionFactory.Create(() =>
        {
            onCall?.Invoke();
            return "ok";
        }, name);

    private static ChatService Create(IChatClient client, IToolSource tools)
    {
        var o = Options.Create(Opts);
        return new ChatService(client, tools, new ToolPolicy(o), new SystemPromptBuilder(),
            new ConversationStore(o), new DenyingApprovalGate(), o, NullLogger<ChatService>.Instance);
    }

    private static ChatService Create(IChatClient client, params AIFunction[] tools) => Create(client, new FakeTools(tools));

    private static readonly IDictionary<string, object?> NoArgs = new Dictionary<string, object?>();

    [TestMethod]
    public async Task ChatService_FirstMessageIsSystem_WithRoleAndAllowedTools()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("hi")]);
        var service = Create(client, Tool("search_catalog"), Tool("cancel_order"));

        await service.RunAsync(User("alice"), null, "hello", new ListSink(), TestContext.CancellationToken);

        var first = client.Requests[0][0];
        Assert.AreEqual(ChatRole.System, first.Role);
        Assert.Contains("customer", first.Text);
        Assert.Contains("search_catalog", first.Text);
        Assert.IsFalse(first.Text.Contains("cancel_order", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task ChatService_Customer_ModelSeesOnlySearchCatalog()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("hi")]);
        var service = Create(client, Tool("search_catalog"), Tool("cancel_order"));

        await service.RunAsync(User("alice"), null, "hello", new ListSink(), TestContext.CancellationToken);

        CollectionAssert.AreEqual(new[] { "search_catalog" }, client.Options[0]!.Tools!.Select(t => t.Name).ToArray());
        Assert.AreEqual(1024, client.Options[0]!.MaxOutputTokens);
    }

    [TestMethod]
    public async Task ChatService_Customer_ScriptedCancel_NotInvoked_DeniedEvent()
    {
        var calls = 0;
        var client = new ScriptedChatClient([ScriptedTurn.Call("cancel_order", NoArgs), ScriptedTurn.Say("sorry")]);
        var service = Create(client, Tool("search_catalog"), Tool("cancel_order", () => calls++));
        var sink = new ListSink();

        await service.RunAsync(User("alice"), null, "cancel", sink, TestContext.CancellationToken);

        Assert.AreEqual(0, calls);
        var call = sink.Events.OfType<ToolCallEvent>().Single();
        Assert.AreEqual("denied", call.Decision);
        Assert.AreEqual("host", call.Layer);
    }

    [TestMethod]
    public async Task ChatService_Support_CancelNeedsApproval_DeniedByGate()
    {
        var calls = 0;
        var client = new ScriptedChatClient([ScriptedTurn.Call("cancel_order", NoArgs), ScriptedTurn.Say("ok")]);
        var service = Create(client, Tool("search_catalog"), Tool("cancel_order", () => calls++));
        var sink = new ListSink();

        await service.RunAsync(User("bob", support: true), null, "cancel", sink, TestContext.CancellationToken);

        Assert.AreEqual(0, calls);
        Assert.AreEqual("approval", sink.Events.OfType<ToolCallEvent>().Single().Layer);
    }

    [TestMethod]
    public async Task ChatService_ModelCallLimit_SendsLimitReached()
    {
        var turns = Enumerable.Range(0, 20).Select(_ => ScriptedTurn.Call("search_catalog", NoArgs)).ToList();
        var client = new ScriptedChatClient(turns);
        var service = Create(client, Tool("search_catalog"));
        var sink = new ListSink();

        await service.RunAsync(User("alice"), null, "loop", sink, TestContext.CancellationToken);

        Assert.AreEqual("model_calls", sink.Events.OfType<LimitReachedEvent>().Single().Limit);
        Assert.IsInstanceOfType<DoneEvent>(sink.Events[^1]);
    }

    [TestMethod]
    public async Task ChatService_History_KeepsLast20()
    {
        var client = new ScriptedChatClient(Enumerable.Range(0, 13).Select(i => ScriptedTurn.Say($"a{i}")));
        var service = Create(client, Tool("search_catalog"));
        var id = await service.RunAsync(User("alice"), null, "m0", new ListSink(), TestContext.CancellationToken);
        for (var i = 1; i < 13; i++)
        {
            await service.RunAsync(User("alice"), id, $"m{i}", new ListSink(), TestContext.CancellationToken);
        }

        var last = client.Requests[^1];
        Assert.HasCount(1 + 20 + 1, last);
        Assert.AreEqual(ChatRole.System, last[0].Role);
        Assert.AreEqual("m12", last[^1].Text);
    }

    [TestMethod]
    public async Task ChatService_StreamsTextAndEndsWithDone()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("hello there")]);
        var service = Create(client, Tool("search_catalog"));
        var sink = new ListSink();

        await service.RunAsync(User("alice"), null, "hi", sink, TestContext.CancellationToken);

        Assert.AreEqual("hello there", sink.Events.OfType<TextEvent>().Single().Delta);
        Assert.IsInstanceOfType<DoneEvent>(sink.Events[^1]);
    }

    [TestMethod]
    public async Task ChatService_OtherException_SendsGenericError()
    {
        var model = Substitute.For<IChatClient>();
        model.GetStreamingResponseAsync(default!, default, default).ReturnsForAnyArgs(_ => throw new InvalidOperationException("secret"));
        var service = Create(model, new NoToolSource());
        var sink = new ListSink();

        await service.RunAsync(User("alice"), null, "hi", sink, TestContext.CancellationToken);

        var error = sink.Events.OfType<ErrorEvent>().Single();
        Assert.IsFalse(error.Message.Contains("secret", StringComparison.Ordinal));
        Assert.IsInstanceOfType<DoneEvent>(sink.Events[^1]);
    }
}
