using ModelContextProtocol.Protocol;
using ModelContextProtocol;
using System.IO.Pipelines;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using System.Net.Http;
#nullable enable
using System.Linq;
using eShop.Assistant;
using eShop.Assistant.Chat;
using eShop.Assistant.Policy;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Policy;

[TestClass]
public class PolicyFunctionTests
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

    private sealed class ListLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }

    private sealed class ApprovingGate : IApprovalGate
    {
        public Task<bool> RequestAsync(PolicyCallContext context, string toolCallId, string tool,
            IReadOnlyDictionary<string, object?> args, ApprovalPreview? preview, IChatEventSink sink, CancellationToken ct) => Task.FromResult(true);
    }

    private static readonly PolicyCallContext Support = new("sub-1", "support", "conv-1");

    private static ToolPolicy CreatePolicy() => new(Options.Create(new AssistantOptions
    {
        Roles = new Dictionary<string, string[]>
        {
            ["support"] = ["get_order", "cancel_order"],
            ["customer"] = ["search_catalog"],
        },
        DestructiveTools = ["cancel_order"],
    }));

    private static AIFunction Tool(string name, Func<string, object?> body, Action? onCall = null) =>
        AIFunctionFactory.Create((string input) =>
        {
            onCall?.Invoke();
            return body(input);
        }, name);

    private static PolicyFunction Wrap(AIFunction inner, PolicyCallContext ctx, ListSink sink, ListLogger? logger = null,
        IApprovalGate? gate = null, int max = 8000) =>
        new(inner, ctx, CreatePolicy(), gate ?? new DenyingApprovalGate(), sink, logger ?? new ListLogger(), max);

    private static AIFunctionArguments Args() => new() { ["input"] = "x" };

    [TestMethod]
    public async Task Denied_InnerNotInvoked_ReturnsDeniedText()
    {
        var calls = 0;
        var sink = new ListSink();
        var fn = Wrap(Tool("get_order", _ => "ok", () => calls++), new("sub-2", "customer", "c"), sink);

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual("denied: get_order is not allowed for role customer", result?.ToString());
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task UnknownTool_Denied()
    {
        var calls = 0;
        var fn = Wrap(Tool("drop_tables", _ => "ok", () => calls++), Support, new ListSink());

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual("denied: drop_tables is not allowed for role support", result?.ToString());
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task Allowed_InvokesInnerOnce()
    {
        var calls = 0;
        var fn = Wrap(Tool("get_order", _ => "order 7", () => calls++), Support, new ListSink());

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual("order 7", result?.ToString());
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task NeedsApproval_WithDenyingGate_InnerNotInvoked()
    {
        var calls = 0;
        var fn = Wrap(Tool("cancel_order", _ => "cancelled", () => calls++), Support, new ListSink());

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.StartsWith("denied:", result?.ToString());
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task NeedsApproval_WithApprovingGate_InvokesInner()
    {
        var calls = 0;
        var fn = Wrap(Tool("cancel_order", _ => "cancelled", () => calls++), Support, new ListSink(), gate: new ApprovingGate());

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual("cancelled", result?.ToString());
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task InvalidArguments_ReturnsErrorText()
    {
        var sink = new ListSink();
        var fn = Wrap(Tool("get_order", _ => throw new ArgumentException("bad id")), Support, sink);

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.StartsWith("error: bad id", result?.ToString());
        var res = sink.Events.OfType<ToolResultEvent>().Single();
        Assert.IsFalse(res.Ok);
    }

    [TestMethod]
    public async Task InfrastructureFailure_TextIsNotExposed()
    {
        var sink = new ListSink();
        var fn = Wrap(Tool("get_order", _ => throw new HttpRequestException("token abc at http://identity.internal")), Support, sink);

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual("error: the tool call failed", result?.ToString());
        var res = sink.Events.OfType<ToolResultEvent>().Single();
        Assert.IsFalse(res.Ok);
        Assert.AreEqual("error: the tool call failed", res.Text);
    }

    [TestMethod]
    public async Task DestructiveToolFailure_SaysOutcomeIsUnknown()
    {
        var sink = new ListSink();
        var fn = Wrap(Tool("cancel_order", _ => throw new HttpRequestException("token abc at http://identity.internal")),
            Support, sink, gate: new ApprovingGate());

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        const string expected = "error: cancel_order failed; the outcome is unknown — check with get_order";
        Assert.AreEqual(expected, result?.ToString());
        var res = sink.Events.OfType<ToolResultEvent>().Single();
        Assert.IsFalse(res.Ok);
        Assert.AreEqual(expected, res.Text);
    }

    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(true, true, false)]
    [DataRow(false, false, true)]
    [DataRow(false, true, true)]
    public async Task McpResult_OkFollowsIsError(bool isError, bool asJson, bool expectedOk)
    {
        var mcp = new CallToolResult { IsError = isError, Content = [new TextContentBlock { Text = "Not cancelled: already shipped" }] };
        object returned = asJson ? JsonSerializer.SerializeToElement(mcp, McpJsonUtilities.DefaultOptions) : mcp;
        var inner = AIFunctionFactory.Create(() => returned, "get_order",
            serializerOptions: McpJsonUtilities.DefaultOptions);
        var sink = new ListSink();
        var fn = Wrap(new RawResult(inner, returned), Support, sink);

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        var res = sink.Events.OfType<ToolResultEvent>().Single();
        Assert.AreEqual(expectedOk, res.Ok);
        Assert.Contains("Not cancelled: already shipped", res.Text);
        Assert.AreEqual(res.Text, result?.ToString());
    }

    /// <summary>Returns the object as it is; AIFunctionFactory alone would serialize it first.</summary>
    private sealed class RawResult(AIFunction inner, object result) : DelegatingAIFunction(inner)
    {
        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            ValueTask.FromResult<object?>(result);
    }

    // eShop.Mcp answers a read tool with the value twice: as a text block and as structuredContent. One copy is enough.
    [TestMethod]
    [DataRow(8000, "{\"id\":7,\"buyer\":\"Jane Fox\"}")]
    [DataRow(10, "{\"id\":7,\"b…[truncated]")]
    public async Task StructuredResult_IsGivenOnce_AsCompactJson(int max, string expected)
    {
        var ct = TestContext.CancellationToken;
        var toServer = new Pipe();
        var toClient = new Pipe();
        var serverTool = McpServerTool.Create(
            () => new { id = 7, buyer = "Jane Fox" },
            new McpServerToolCreateOptions { Name = "get_order", UseStructuredContent = true });
        await using var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            new McpServerOptions { ToolCollection = [serverTool] });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = server.RunAsync(stop.Token);

        await using (var client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: ct))
        {
            var sink = new ListSink();
            var fn = Wrap((await client.ListToolsAsync(cancellationToken: ct)).Single(), Support, sink, max: max);

            var result = await fn.InvokeAsync(new AIFunctionArguments(), ct);

            Assert.AreEqual(expected, result?.ToString());
            Assert.AreEqual(expected, sink.Events.OfType<ToolResultEvent>().Single().Text);
        }

        await stop.CancelAsync();
        try
        {
            await serving;
        }
        catch (OperationCanceledException)
        {
        }
    }

    [TestMethod]
    public async Task LargeResult_TruncatedWithMarker()
    {
        var sink = new ListSink();
        var fn = Wrap(Tool("get_order", _ => new string('a', 20000)), Support, sink);

        var result = await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.AreEqual(new string('a', 8000) + "…[truncated]", result?.ToString());
        Assert.IsTrue(sink.Events.OfType<ToolResultEvent>().Single().Ok);
    }

    [TestMethod]
    public async Task EveryCall_IsLogged()
    {
        var logger = new ListLogger();
        var fn = Wrap(Tool("get_order", _ => "ok"), Support, new ListSink(), logger);

        await fn.InvokeAsync(Args(), TestContext.CancellationToken);

        Assert.HasCount(1, logger.Lines);
        Assert.Contains("get_order", logger.Lines[0]);
        Assert.Contains("Allowed", logger.Lines[0]);
        Assert.Contains("sub-1", logger.Lines[0]);
    }

    [TestMethod]
    public async Task Events_HaveDecisionAndLayer()
    {
        var sink = new ListSink();
        var allowed = Wrap(Tool("get_order", _ => "ok"), Support, sink);
        var denied = Wrap(Tool("search_catalog", _ => "ok"), Support, sink);

        await allowed.InvokeAsync(Args(), TestContext.CancellationToken);
        await denied.InvokeAsync(Args(), TestContext.CancellationToken);

        var calls = sink.Events.OfType<ToolCallEvent>().ToList();
        Assert.AreEqual("allowed", calls[0].Decision);
        Assert.IsNull(calls[0].Layer);
        Assert.AreEqual("x", calls[0].Arguments["input"]);
        Assert.AreEqual("denied", calls[1].Decision);
        Assert.AreEqual("host", calls[1].Layer);
        Assert.HasCount(1, sink.Events.OfType<ToolResultEvent>());
    }
}
