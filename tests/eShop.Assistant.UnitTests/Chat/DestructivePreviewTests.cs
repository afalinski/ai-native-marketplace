#nullable enable
using System.IO.Pipelines;
using System.Linq;
using System.Text.Json;
using eShop.Assistant;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace eShop.Assistant.UnitTests.Chat;

/// <summary>What the confirmation card shows: a read-only preview fetched by the host through the same policy path.</summary>
[TestClass]
public class DestructivePreviewTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed record Line(string ProductName, int Units);

    private sealed record Order(int Id, string Status, string BuyerName, decimal Total, Line[] Lines);

    private static readonly Order Order7 = new(7, "Submitted", "PREVIEW-BUYER", 42.5m, [new("Trail Map", 2)]);

    private static readonly AssistantOptions Opts = new()
    {
        MaxModelCalls = 8,
        TokenBudget = 30_000,
        MaxOutputTokens = 1024,
        HistoryMessages = 20,
        ToolResultMaxChars = 8000,
        ApprovalTimeoutSeconds = 300,
        Roles = new Dictionary<string, string[]> { ["support"] = ["get_order", "cancel_order"] },
        DestructiveTools = ["cancel_order"],
        DestructivePreviews = new()
        {
            ["cancel_order"] = new() { Tool = "get_order", Arguments = new() { ["order_id"] = "order_id" } },
        },
    };

    private readonly ChatServiceTests.ListSink _sink = new();
    private readonly ScriptedChatClient _model = new(
    [
        ScriptedTurn.Call("cancel_order", new Dictionary<string, object?> { ["order_id"] = 7, ["reason"] = "duplicate" }),
        ScriptedTurn.Say("done"),
    ]);
    private int _cancelled;

    // Runs one turn and rejects the card, so only the preview can have touched the order.
    private async Task<ConfirmRequiredEvent> CardAsync(AssistantOptions options, params AIFunction[] readTools)
    {
        var o = Options.Create(options);
        var approvals = new ApprovalStore(new FakeTimeProvider(), o);
        var cancel = AIFunctionFactory.Create((int order_id, string reason) =>
        {
            _cancelled++;
            return "cancelled";
        }, "cancel_order");
        var service = new ChatService(_model, new ChatServiceTests.FakeTools([.. readTools, cancel]), new ToolPolicy(o),
            new SystemPromptBuilder(), new ConversationStore(o, TimeProvider.System),
            new StoreApprovalGate(approvals, NullLogger<StoreApprovalGate>.Instance), o, NullLogger<ChatService>.Instance);

        var sink = new CardSink(_sink);
        var run = service.RunAsync(ChatServiceTests.User("bob", support: true), null, "cancel order 7", sink,
            TestContext.CancellationToken);
        // A real MCP preview is asynchronous; a run that ends without a card fails the cast.
        var card = (ConfirmRequiredEvent)await await Task.WhenAny(
            sink.Card.Task, run.ContinueWith(_ => (ChatEvent)new DoneEvent(), TestContext.CancellationToken));
        Assert.IsTrue(approvals.TryComplete(card.ApprovalId, "bob", approve: false));
        await run;
        Assert.AreEqual(0, _cancelled);
        return card;
    }

    private sealed class CardSink(IChatEventSink inner) : IChatEventSink
    {
        public TaskCompletionSource<ChatEvent> Card { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
        {
            await inner.WriteAsync(e, ct);
            if (e is ConfirmRequiredEvent)
            {
                // The gate waits for the answer only after this call returns; an early answer is kept by the store.
                Card.TrySetResult(e);
            }
        }
    }

    private static AIFunction GetOrder(Func<int, object> body) =>
        AIFunctionFactory.Create((int order_id) => body(order_id), "get_order");

    private static void AssertOrder7(ApprovalPreview preview)
    {
        Assert.IsTrue(preview.Ok);
        Assert.IsNull(preview.Note);
        var data = preview.Data!.Value;
        Assert.AreEqual(7, data.GetProperty("id").GetInt32());
        Assert.AreEqual("PREVIEW-BUYER", data.GetProperty("buyerName").GetString());
        Assert.AreEqual("Submitted", data.GetProperty("status").GetString());
        Assert.AreEqual(42.5m, data.GetProperty("total").GetDecimal());
        Assert.AreEqual("Trail Map", data.GetProperty("lines")[0].GetProperty("productName").GetString());
    }

    [TestMethod]
    public async Task Card_CarriesThePreview_FetchedThroughThePolicyAsATracedCall()
    {
        var asked = new List<int>();

        var card = await CardAsync(Opts, GetOrder(id =>
        {
            asked.Add(id);
            return Order7;
        }));

        CollectionAssert.AreEqual(new[] { 7 }, asked);
        Assert.AreEqual("get_order", card.Preview!.Tool);
        AssertOrder7(card.Preview);
        var types = _sink.Events.Select(e => e.Type).Take(3).ToArray();
        CollectionAssert.AreEqual(new[] { "tool_call", "tool_result", "confirm_required" }, types);
        var call = (ToolCallEvent)_sink.Events[0];
        Assert.AreEqual("get_order", call.Name);
        Assert.AreEqual("allowed", call.Decision);
        // Its own id: the trace pairs results with calls by id.
        var cancelCall = _sink.Events.OfType<ToolCallEvent>().Single(e => e.Name == "cancel_order");
        Assert.AreNotEqual(cancelCall.Id, call.Id);
        Assert.AreEqual(call.Id, ((ToolResultEvent)_sink.Events[1]).Id);
    }

    [TestMethod]
    public async Task PreviewData_IsNotGivenToTheModel()
    {
        await CardAsync(Opts, GetOrder(_ => Order7));

        var seen = _model.Requests.SelectMany(r => r).SelectMany(m => m.Contents)
            .Select(c => c is FunctionResultContent r ? r.Result?.ToString() : c.ToString());
        Assert.IsFalse(seen.Any(s => s?.Contains("PREVIEW-BUYER", StringComparison.Ordinal) == true));
    }

    [TestMethod]
    public async Task PreviewFails_TheCardSaysSo_AndStillAsks()
    {
        var card = await CardAsync(Opts, GetOrder(id => throw new McpException($"Order {id} not found.")));

        Assert.IsFalse(card.Preview!.Ok);
        Assert.Contains("could not be loaded", card.Preview.Note!);
        Assert.Contains("Order 7 not found.", card.Preview.Note!);
        Assert.IsNull(card.Preview.Data);
    }

    [TestMethod]
    public async Task PreviewToolMissing_TheCardSaysSo()
    {
        var card = await CardAsync(Opts);

        Assert.IsFalse(card.Preview!.Ok);
        Assert.Contains("could not be loaded", card.Preview.Note!);
    }

    [TestMethod]
    public async Task PreviewToolNotAllowedForTheRole_IsDeniedAndNotRun()
    {
        var options = new AssistantOptions
        {
            MaxModelCalls = 8,
            TokenBudget = 30_000,
            MaxOutputTokens = 1024,
            HistoryMessages = 20,
            ToolResultMaxChars = 8000,
            ApprovalTimeoutSeconds = 300,
            Roles = new Dictionary<string, string[]> { ["support"] = ["cancel_order"] },
            DestructiveTools = ["cancel_order"],
            DestructivePreviews = Opts.DestructivePreviews,
        };
        var reads = 0;

        var card = await CardAsync(options, GetOrder(_ =>
        {
            reads++;
            return Order7;
        }));

        Assert.AreEqual(0, reads);
        Assert.IsFalse(card.Preview!.Ok);
        Assert.AreEqual("denied", _sink.Events.OfType<ToolCallEvent>().First(e => e.Name == "get_order").Decision);
    }

    // The role check comes first: a call that may not happen must not read the order either.
    [TestMethod]
    public async Task CustomerCancel_IsDeniedWithoutReadingTheOrder()
    {
        var options = new AssistantOptions
        {
            MaxModelCalls = 8,
            TokenBudget = 30_000,
            MaxOutputTokens = 1024,
            HistoryMessages = 20,
            ToolResultMaxChars = 8000,
            ApprovalTimeoutSeconds = 300,
            Roles = new Dictionary<string, string[]> { ["support"] = ["cancel_order"], ["customer"] = ["get_order"] },
            DestructiveTools = ["cancel_order"],
            DestructivePreviews = Opts.DestructivePreviews,
        };
        var o = Options.Create(options);
        var reads = 0;
        var cancel = AIFunctionFactory.Create((int order_id, string reason) => "cancelled", "cancel_order");
        var service = new ChatService(_model, new ChatServiceTests.FakeTools(GetOrder(_ =>
            {
                reads++;
                return Order7;
            }), cancel), new ToolPolicy(o), new SystemPromptBuilder(), new ConversationStore(o, TimeProvider.System),
            new DenyingApprovalGate(), o, NullLogger<ChatService>.Instance);

        await service.RunAsync(ChatServiceTests.User("alice"), null, "cancel order 7", _sink,
            TestContext.CancellationToken);

        Assert.AreEqual(0, reads);
        var call = _sink.Events.OfType<ToolCallEvent>().Single();
        Assert.AreEqual(("cancel_order", "denied", "host"), (call.Name, call.Decision, call.Layer));
    }

    [TestMethod]
    public async Task PreviewThatDoesNotAnswerInTime_TheCardSaysSo_AndTheTraceHasAResult()
    {
        var time = new FakeTimeProvider();
        var slow = AIFunctionFactory.Create(async (int order_id, CancellationToken ct) =>
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return Order7;
        }, "get_order");
        var previews = Previews(slow, time, maxChars: 8000);

        var fetch = previews.FetchAsync(
            "cancel_order", new Dictionary<string, object?> { ["order_id"] = 7 }, "call-1", _sink,
            TestContext.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(9));
        Assert.IsFalse(fetch.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        var preview = await fetch;

        Assert.IsFalse(preview!.Ok);
        Assert.Contains("did not answer in time", preview.Note!);
        var result = _sink.Events.OfType<ToolResultEvent>().Single();
        Assert.AreEqual(("call-1-preview", false), (result.Id, result.Ok));
    }

    [TestMethod]
    public async Task CancelledRequest_IsNotReportedAsAPreviewFailure()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var slow = AIFunctionFactory.Create(async (int order_id, CancellationToken ct) =>
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return Order7;
        }, "get_order");

        var fetch = Previews(slow, new FakeTimeProvider(), maxChars: 8000).FetchAsync(
            "cancel_order", new Dictionary<string, object?> { ["order_id"] = 7 }, "call-1", _sink, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => fetch);
    }

    [TestMethod]
    public async Task PreviewLargerThanTheResultCap_IsNotPutOnTheCard()
    {
        var card = await CardAsync(Opts, GetOrder(_ => Order7 with { BuyerName = new string('x', 9000) }));

        Assert.IsFalse(card.Preview!.Ok);
        Assert.IsNull(card.Preview.Data);
        Assert.Contains("too large", card.Preview.Note!);
        Assert.IsLessThan(1000, card.Preview.Note!.Length);
    }

    // McpClientTool hands over the server's answer indented. The limit is about the data, not about that whitespace.
    [TestMethod]
    public async Task PreviewSize_IsMeasuredWithoutIndentation()
    {
        var order = Order7 with { Lines = [.. Enumerable.Repeat(new Line("Trail Map", 2), 150)] };
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        var indented = JsonSerializer.SerializeToElement(new { structuredContent = order }, options);
        var answer = JsonDocument.Parse(JsonSerializer.Serialize(indented, options)).RootElement.Clone();
        Assert.IsGreaterThan(Opts.ToolResultMaxChars, answer.GetProperty("structuredContent").GetRawText().Length);

        var card = await CardAsync(Opts, GetOrder(_ => answer));

        Assert.IsTrue(card.Preview!.Ok, card.Preview.Note);
    }

    private DestructivePreviews Previews(AIFunction read, TimeProvider time, int maxChars)
    {
        var policy = new ToolPolicy(Options.Create(Opts));
        var wrapped = new PolicyFunction(
            read, new("bob", "support", "conv-1"), policy, new DenyingApprovalGate(), _sink, NullLogger.Instance, maxChars);
        return new DestructivePreviews(
            Opts.DestructivePreviews, _ => wrapped, TimeSpan.FromSeconds(10), time, maxChars);
    }

    [TestMethod]
    public async Task NoPreviewConfigured_CardHasNone()
    {
        var card = await CardAsync(ChatServiceTests.Opts);

        Assert.IsNull(card.Preview);
    }

    // McpClientTool wraps the server's answer. The card must get the order itself, and a server error as a failure.
    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public async Task McpTool_PreviewReadsTheServerAnswer(bool found, bool structured)
    {
        var ct = TestContext.CancellationToken;
        var toServer = new Pipe();
        var toClient = new Pipe();
        var serverTool = McpServerTool.Create(
            (int order_id) => found ? Order7 : throw new McpException($"Order {order_id} not found."),
            new McpServerToolCreateOptions { Name = "get_order", UseStructuredContent = structured });
        await using var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            new McpServerOptions { ToolCollection = [serverTool] });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = server.RunAsync(stop.Token);

        await using (var client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: ct))
        {
            var tool = (await client.ListToolsAsync(cancellationToken: ct)).Single();

            var card = await CardAsync(Opts, tool);

            if (found)
            {
                AssertOrder7(card.Preview!);
            }
            else
            {
                Assert.IsFalse(card.Preview!.Ok);
                Assert.Contains("Order 7 not found.", card.Preview.Note!);
            }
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
}
