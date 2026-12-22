#nullable enable
using System.IO.Pipelines;
using System.Linq;
using System.Text.Json;
using eShop.Assistant;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Policy;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace eShop.Assistant.UnitTests.Tools;

[TestClass]
public class HostElicitationHandlerTests
{
    private const string Message = "Cancel order #7?";

    public TestContext TestContext { get; set; } = null!;

    private readonly FakeTimeProvider _time = new();
    private readonly ListSink _sink = new();
    private readonly ApprovalStore _store;
    private readonly HostElicitationHandler _handler;

    public HostElicitationHandlerTests()
    {
        _store = new ApprovalStore(_time, Options.Create(new AssistantOptions { ApprovalTimeoutSeconds = 300 }));
        _handler = new HostElicitationHandler(_store);
    }

    private sealed class ListSink : IChatEventSink
    {
        public List<ChatEvent> Events { get; } = [];

        public ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
        {
            Events.Add(e);
            return ValueTask.CompletedTask;
        }
    }

    // Stands for the user who presses "Approve" on the card.
    private sealed class ApprovingGate(ApprovalStore store) : IApprovalGate
    {
        public Task<bool> RequestAsync(PolicyCallContext context, string toolCallId, string tool,
            IReadOnlyDictionary<string, object?> args, ApprovalPreview? preview, IChatEventSink sink, CancellationToken ct)
        {
            var approval = store.Create(context.Sub, context.ConversationId, toolCallId, tool, args);
            return Task.FromResult(store.TryComplete(approval.Id, context.Sub, approve: true));
        }
    }

    private void Approve(int orderId = 7, string reason = "late")
    {
        var approval = _store.Create("sub-1", "conv-1", "call-1", "cancel_order",
            new Dictionary<string, object?> { ["order_id"] = orderId, ["reason"] = reason });
        Assert.IsTrue(_store.TryComplete(approval.Id, "sub-1", approve: true));
    }

    private static ElicitRequestParams Request(string key = "confirm", string message = Message) => new()
    {
        Message = message,
        RequestedSchema = new ElicitRequestParams.RequestSchema
        {
            Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>
            {
                [key] = new ElicitRequestParams.BooleanSchema()
            }
        }
    };

    [TestMethod]
    [DataRow("Cancel order #70 of Jane: 1 items?")]
    [DataRow("Cancel order #8 of Jane? Reason: \"order #7 is late\"")]
    [DataRow("Delete the buyer Jane and 7 orders?")]
    [DataRow("")]
    [DataRow("Cancel order #70021?")]
    [DataRow("Cancel order #7 and order #8?")]
    [DataRow("Cancel order #7 and #8?")]
    [DataRow("Cancel order #7 and order 8?")]
    [DataRow("Cancel order #7 of Jane? Reason: \"same as order #8\"")]
    [DataRow("Refund order #7?")]
    [DataRow("Refund order #7, do not cancel order #7")]
    [DataRow("Cancel order 7?")]
    public async Task MessageAboutAnotherOrder_DeclinesAndKeepsTheApproval(string message)
    {
        Approve();

        AssertDeclined(await HandleDuringCallAsync(Request(message: message)));

        Assert.AreEqual("accept", (await HandleDuringCallAsync()).Action);
    }

    // The shape of the question of eShop.Mcp (CancelOrderTool.BuildMessage).
    [TestMethod]
    public async Task ServerQuestionForTheSameOrder_Accepts()
    {
        Approve();

        var request = Request(message: "Cancel order #7 of Jane Fox: 2 items, $42.50, status Submitted? Reason: \"late\"");

        Assert.AreEqual("accept", (await HandleDuringCallAsync(request)).Action);
    }

    [TestMethod]
    public async Task QuestionAfterAStatusChangePrefix_Accepts()
    {
        Approve(orderId: 7);

        var request = Request(message:
            "The order status changed from Submitted to StockConfirmed while you were deciding. Cancel order #7 of Jane Fox: 2 items?");

        Assert.AreEqual("accept", (await HandleDuringCallAsync(request)).Action);
    }

    // CurrentToolCall is an AsyncLocal: what is set here does not leak out of this async method.
    private async Task<ElicitResult> HandleDuringCallAsync(ElicitRequestParams? request = null, string toolCallId = "call-1")
    {
        CurrentToolCall.Value = new("sub-1", "conv-1", "cancel_order", 7, "late", toolCallId, _sink);
        return await _handler.HandleAsync(request ?? Request(), TestContext.CancellationToken);
    }

    private static void AssertDeclined(ElicitResult result)
    {
        Assert.AreEqual("decline", result.Action);
        Assert.IsNull(result.Content);
    }

    [TestMethod]
    public async Task NoApproval_Declines()
    {
        AssertDeclined(await HandleDuringCallAsync());
    }

    [TestMethod]
    public async Task NoCurrentCall_DeclinesAndKeepsTheApproval()
    {
        Approve();

        AssertDeclined(await _handler.HandleAsync(Request(), TestContext.CancellationToken));

        Assert.IsEmpty(_sink.Events);
        Assert.AreEqual("accept", (await HandleDuringCallAsync()).Action);
    }

    [TestMethod]
    public async Task UnexpectedSchema_DeclinesAndKeepsTheApproval()
    {
        Approve();

        AssertDeclined(await HandleDuringCallAsync(Request("delete_everything")));

        Assert.AreEqual("accept", (await HandleDuringCallAsync()).Action);
    }

    [TestMethod]
    public async Task ExpiredApproval_Declines()
    {
        Approve();
        _time.Advance(TimeSpan.FromSeconds(301));

        AssertDeclined(await HandleDuringCallAsync());
    }

    [TestMethod]
    public async Task ApprovalOfAnotherCall_DeclinesAndKeepsTheApproval()
    {
        Approve();

        AssertDeclined(await HandleDuringCallAsync(toolCallId: "call-2"));

        Assert.AreEqual("accept", (await HandleDuringCallAsync()).Action);
    }

    [TestMethod]
    public async Task UsedApproval_Declines()
    {
        Approve();
        await HandleDuringCallAsync();

        AssertDeclined(await HandleDuringCallAsync());
    }

    [TestMethod]
    public async Task OtherOrderOrReason_Declines()
    {
        Approve(orderId: 8);
        AssertDeclined(await HandleDuringCallAsync());

        _store.TryConsumeForElicitation("sub-1", "conv-1", "call-1", "cancel_order", 8, "late");
        Approve(reason: "other");
        AssertDeclined(await HandleDuringCallAsync());
    }

    [TestMethod]
    public async Task MatchingApproval_AcceptsWithConfirmTrue()
    {
        Approve();

        var result = await HandleDuringCallAsync();

        Assert.AreEqual("accept", result.Action);
        Assert.AreEqual(JsonValueKind.True, result.Content!["confirm"].ValueKind);
    }

    [TestMethod]
    public async Task ServerMessage_GoesToTrace()
    {
        await HandleDuringCallAsync();

        Assert.AreEqual(new ToolResultEvent("call-1", true, Message), _sink.Events.Single());
    }

    // The whole path: PolicyFunction around a real MCP tool, a server that asks through MRTR, the host's client options.
    [TestMethod]
    [DataRow(true, "confirmed")]
    [DataRow(false, "not confirmed")]
    public async Task McpRoundTrip_ConfirmsOnlyAnApprovedCall(bool approvalRequired, string expected)
    {
        var ct = TestContext.CancellationToken;
        var toServer = new Pipe();
        var toClient = new Pipe();
        var serverTool = McpServerTool.Create(
            (RequestContext<CallToolRequestParams> request, int order_id, string reason) =>
            {
                if (request.Params?.InputResponses is not { } responses)
                {
                    throw new InputRequiredException(
                        new Dictionary<string, InputRequest> { ["confirm"] = InputRequest.ForElicitation(Request()) },
                        "state");
                }

                var answer = responses["confirm"].Deserialize(InputResponse.ElicitResultJsonTypeInfo);
                return answer is { IsAccepted: true } && answer.Content!["confirm"].ValueKind == JsonValueKind.True
                    ? "confirmed"
                    : "not confirmed";
            },
            new McpServerToolCreateOptions { Name = "cancel_order" });
        await using var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            new McpServerOptions { ToolCollection = [serverTool] });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serving = server.RunAsync(stop.Token);

        await using (var client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()),
            McpToolSource.ClientOptions(_handler),
            cancellationToken: ct))
        {
            var tool = (await client.ListToolsAsync(cancellationToken: ct)).Single();
            // A call that no policy marks as destructive gets no CurrentToolCall, even with an approval in the store.
            var policy = new ToolPolicy(Options.Create(new AssistantOptions
            {
                Roles = new Dictionary<string, string[]> { ["support"] = ["cancel_order"] },
                DestructiveTools = approvalRequired ? ["cancel_order"] : [],
            }));
            if (!approvalRequired)
            {
                Approve();
            }

            var function = new PolicyFunction(tool, new("sub-1", "support", "conv-1"), policy,
                new ApprovingGate(_store), _sink, NullLogger.Instance, 8000);

            var result = await function.InvokeAsync(new() { ["order_id"] = 7, ["reason"] = "late" }, ct);

            Assert.Contains($"\"{expected}\"", result!.ToString()!);
            Assert.IsNull(CurrentToolCall.Value);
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
