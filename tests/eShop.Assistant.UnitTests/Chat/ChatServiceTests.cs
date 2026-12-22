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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Chat;

[TestClass]
public class ChatServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    internal sealed class ListSink : IChatEventSink
    {
        public List<ChatEvent> Events { get; } = [];

        public ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
        {
            Events.Add(e);
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class FakeTools(params AIFunction[] tools) : IToolSource
    {
        public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AIFunction>>(tools);
    }

    internal static readonly AssistantOptions Opts = new()
    {
        Model = "m",
        MaxModelCalls = 8,
        TokenBudget = 30_000,
        MaxOutputTokens = 1024,
        HistoryMessages = 20,
        ToolResultMaxChars = 8000,
        ApprovalTimeoutSeconds = 300,
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = ["search_catalog", "cancel_order"],
            ["customer"] = ["search_catalog"],
        },
        DestructiveTools = ["cancel_order"],
    };

    private sealed class ListLogger : ILogger<ChatService>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }

    // The allowlist of the spec: most of these names are missing from the fake tool sources below.
    private static readonly AssistantOptions FullAllowlist = new()
    {
        MaxModelCalls = 8,
        TokenBudget = 30_000,
        MaxOutputTokens = 1024,
        HistoryMessages = 20,
        ToolResultMaxChars = 8000,
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = ["search_catalog", "get_order", "find_stuck_orders", "cancel_order"],
            ["customer"] = ["search_catalog"],
        },
        DestructiveTools = ["cancel_order"],
    };

    private static ChatService CreateWithFullAllowlist(IChatClient client, ILogger<ChatService> logger, params AIFunction[] tools)
    {
        var o = Options.Create(FullAllowlist);
        return new ChatService(client, new FakeTools(tools), new ToolPolicy(o), new SystemPromptBuilder(),
            new ConversationStore(o, TimeProvider.System), new DenyingApprovalGate(), o, logger);
    }

    private static List<string?> ToolResults(ScriptedChatClient client) =>
        client.Requests[^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .Select(r => r.Result?.ToString()).ToList();

    internal static ClaimsPrincipal User(string sub, bool support = false)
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
            new ConversationStore(o, TimeProvider.System), new DenyingApprovalGate(), o, NullLogger<ChatService>.Instance);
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

    // The model client is a singleton in the host: a turn must not dispose it.
    [TestMethod]
    public async Task ChatService_DoesNotDisposeTheModel()
    {
        var model = new DisposeCountingClient(new ScriptedChatClient([ScriptedTurn.Say("one"), ScriptedTurn.Say("two")]));
        var service = Create(model, new NoToolSource());

        await service.RunAsync(User("alice"), null, "hi", new ListSink(), TestContext.CancellationToken);
        await service.RunAsync(User("alice"), null, "again", new ListSink(), TestContext.CancellationToken);

        Assert.AreEqual(0, model.Disposals);
    }

    private sealed class DisposeCountingClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        public int Disposals { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposals++;
            base.Dispose(disposing);
        }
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

    [TestMethod]
    public void ChatService_History_TrimNeverSplitsToolExchange()
    {
        var store = new ConversationStore(Options.Create(Opts), TimeProvider.System);
        store.Append("alice", "c1",
        [
            new ChatMessage(ChatRole.User, "q"),
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call_1", "search_catalog")]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_1", "ok")]),
            new ChatMessage(ChatRole.Assistant, "answer"),
        ]);
        store.Append("alice", "c1", Enumerable.Range(0, 17).Select(i => new ChatMessage(i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, $"m{i}")));

        var window = store.History("alice", "c1");

        Assert.AreEqual(ChatRole.User, window[0].Role);
        Assert.IsLessThanOrEqualTo(20, window.Count);
        var calls = window.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(c => c.CallId).ToList();
        var results = window.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(c => c.CallId).ToList();
        CollectionAssert.AreEquivalent(calls, results);
    }

    [TestMethod]
    public async Task ChatService_MissingSub_FailsClosed_NoModelCall()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("hi")]);
        var service = Create(client, Tool("search_catalog"));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", "support")], "test"));

        await Assert.ThrowsAsync<MissingSubjectException>(
            () => service.RunAsync(anonymous, null, "hi", new ListSink(), TestContext.CancellationToken));

        Assert.IsEmpty(client.Requests);
    }

    [TestMethod]
    [DataRow("has space")]
    [DataRow("../x")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task ChatService_InvalidConversationId_Rejected_NoModelCall(string id)
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("hi")]);
        var service = Create(client, Tool("search_catalog"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.RunAsync(User("alice"), id, "hi", new ListSink(), TestContext.CancellationToken));

        Assert.IsEmpty(client.Requests);
    }

    [TestMethod]
    public async Task CustomerHiddenByServer_CallDeniedAndAudited()
    {
        var calls = 0;
        var client = new ScriptedChatClient(
        [
            ScriptedTurn.Call("find_stuck_orders", NoArgs),
            ScriptedTurn.Call("cancel_order", NoArgs),
            ScriptedTurn.Say("sorry"),
        ]);
        var logger = new ListLogger();
        var service = CreateWithFullAllowlist(client, logger, Tool("search_catalog", () => calls++));
        var sink = new ListSink();

        await service.RunAsync(User("alice"), null, "cancel stuck orders", sink, TestContext.CancellationToken);

        Assert.AreEqual(0, calls);
        var events = sink.Events.OfType<ToolCallEvent>().ToList();
        CollectionAssert.AreEqual(new[] { "find_stuck_orders", "cancel_order" }, events.Select(e => e.Name).ToArray());
        Assert.IsTrue(events.All(e => e.Decision == "denied" && e.Layer == "host"));
        CollectionAssert.AreEqual(
            new[]
            {
                "denied: find_stuck_orders is not allowed for role customer",
                "denied: cancel_order is not allowed for role customer",
            },
            ToolResults(client));
        CollectionAssert.AreEqual(
            new[]
            {
                "ToolCall alice customer find_stuck_orders Denied",
                "ToolCall alice customer cancel_order Denied",
            },
            logger.Lines);
        CollectionAssert.AreEqual(new[] { "search_catalog" }, client.Options[0]!.Tools!.Select(t => t.Name).ToArray());
    }

    [TestMethod]
    public async Task SupportToolMissingFromServer_ReportsUnavailable()
    {
        var calls = 0;
        var client = new ScriptedChatClient([ScriptedTurn.Call("get_order", NoArgs), ScriptedTurn.Say("sorry")]);
        var service = CreateWithFullAllowlist(client, NullLogger<ChatService>.Instance, Tool("search_catalog", () => calls++));
        var sink = new ListSink();

        await service.RunAsync(User("bob", support: true), null, "show order", sink, TestContext.CancellationToken);

        Assert.AreEqual(0, calls);
        Assert.IsEmpty(sink.Events.OfType<ErrorEvent>().ToList());
        var result = sink.Events.OfType<ToolResultEvent>().Single();
        Assert.IsFalse(result.Ok);
        Assert.AreEqual("error: get_order is not available", result.Text);
        CollectionAssert.AreEqual(new[] { "error: get_order is not available" }, ToolResults(client));
        CollectionAssert.AreEqual(new[] { "search_catalog" }, client.Options[0]!.Tools!.Select(t => t.Name).ToArray());
        var system = client.Requests[0][0].Text;
        Assert.IsFalse(system.Contains("get_order", StringComparison.Ordinal));
        Assert.IsFalse(system.Contains("cancel_order", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task SupportDestructiveToolMissingFromServer_DeniedWithoutApproval()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Call("cancel_order", NoArgs), ScriptedTurn.Say("sorry")]);
        var logger = new ListLogger();
        var service = CreateWithFullAllowlist(client, logger, Tool("search_catalog"));
        var sink = new ListSink();

        // A request to the gate of this service would show as a denial by the "approval" layer.
        await service.RunAsync(User("bob", support: true), null, "cancel", sink, TestContext.CancellationToken);

        var call = sink.Events.OfType<ToolCallEvent>().Single();
        Assert.AreEqual("denied", call.Decision);
        Assert.AreEqual("host", call.Layer);
        Assert.IsEmpty(sink.Events.OfType<ConfirmRequiredEvent>().ToList());
        CollectionAssert.AreEqual(new[] { "error: cancel_order is not available" }, ToolResults(client));
        CollectionAssert.AreEqual(new[] { "ToolCall bob support cancel_order Denied" }, logger.Lines);
    }
}
