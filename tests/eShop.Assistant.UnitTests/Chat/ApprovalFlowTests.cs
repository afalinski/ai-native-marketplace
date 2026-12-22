#nullable enable
using System.Linq;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Chat;

/// <summary>ChatService, PolicyFunction, StoreApprovalGate and ApprovalStore together; only the model, the tool and the clock are fake.</summary>
[TestClass]
public class ApprovalFlowTests
{
    public TestContext TestContext { get; set; } = null!;

    private const string Conversation = "c1";

    private readonly FakeTimeProvider _time = new();
    private readonly ChatServiceTests.ListSink _sink = new();
    private readonly ScriptedChatClient _model = new(
    [
        ScriptedTurn.Call("cancel_order", new Dictionary<string, object?> { ["order_id"] = 7, ["reason"] = "duplicate" }),
        ScriptedTurn.Say("done"),
    ]);
    private readonly ApprovalStore _approvals;
    private readonly ChatService _service;
    private readonly ListLogger _gateLog = new();
    private int _calls;
    private (int OrderId, string Reason) _received;

    public ApprovalFlowTests()
    {
        var o = Options.Create(ChatServiceTests.Opts);
        _approvals = new ApprovalStore(_time, o);
        var cancelOrder = AIFunctionFactory.Create((int order_id, string reason) =>
        {
            _calls++;
            _received = (order_id, reason);
            return "cancelled";
        }, "cancel_order");
        _service = new ChatService(_model, new ChatServiceTests.FakeTools(cancelOrder), new ToolPolicy(o), new SystemPromptBuilder(),
            new ConversationStore(o, TimeProvider.System), new StoreApprovalGate(_approvals, _gateLog), o,
            NullLogger<ChatService>.Instance);
    }

    private Task<string> Run(IChatEventSink sink, CancellationToken ct) =>
        _service.RunAsync(ChatServiceTests.User("bob", support: true), Conversation, "cancel order 7", sink, ct);

    // Everything before the approval wait completes synchronously here (scripted model, in-memory sink), so on return the
    // card is out and the gate is already waiting on the fake clock: no polling, no real delays.
    private (Task<string> Run, ConfirmRequiredEvent Card) StartTurn(CancellationToken ct)
    {
        var run = Run(_sink, ct);
        var card = _sink.Events.OfType<ConfirmRequiredEvent>().Single();
        Assert.IsFalse(run.IsCompleted);
        return (run, card);
    }

    private void AssertNotApproved()
    {
        Assert.AreEqual(0, _calls);
        var call = _sink.Events.OfType<ToolCallEvent>().Single();
        Assert.AreEqual("denied", call.Decision);
        Assert.AreEqual("approval", call.Layer);
        var result = _model.Requests[^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single();
        Assert.AreEqual("denied: cancel_order was not approved", result.Result?.ToString());
        Assert.IsInstanceOfType<DoneEvent>(_sink.Events[^1]);
    }

    [TestMethod]
    public async Task NoAnswer_ToolNotInvoked()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var (run, _) = StartTurn(cts.Token);

        _time.Advance(TimeSpan.FromSeconds(299));

        // The card stops the loop: no tool call and no further model call while nobody has answered.
        Assert.IsFalse(run.IsCompleted);
        Assert.AreEqual(0, _calls);
        Assert.HasCount(1, _model.Requests);

        await cts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => run);
        Assert.AreEqual(0, _calls);
    }

    [TestMethod]
    public async Task Deny_ToolNotInvoked()
    {
        var (run, card) = StartTurn(TestContext.CancellationToken);

        Assert.IsTrue(_approvals.TryComplete(card.ApprovalId, "bob", approve: false));
        await run;

        AssertNotApproved();
    }

    [TestMethod]
    public async Task Expiry_ToolNotInvoked()
    {
        var (run, card) = StartTurn(TestContext.CancellationToken);

        _time.Advance(TimeSpan.FromSeconds(300));
        await run;

        AssertNotApproved();
        Assert.IsFalse(_approvals.TryComplete(card.ApprovalId, "bob", approve: true));
    }

    [TestMethod]
    public async Task StreamClosedWhilePending_ToolNotInvoked()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var (run, card) = StartTurn(cts.Token);

        await cts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => run);

        Assert.AreEqual(0, _calls);
        Assert.HasCount(1, _model.Requests);
        Assert.IsFalse(_approvals.TryComplete(card.ApprovalId, "bob", approve: true));
        Assert.AreEqual("ToolCall bob support cancel_order Cancelled", _gateLog.Lines.Single());
    }

    [TestMethod]
    public async Task Approve_ToolInvokedExactlyOnce()
    {
        var (run, card) = StartTurn(TestContext.CancellationToken);

        Assert.IsTrue(_approvals.TryComplete(card.ApprovalId, "bob", approve: true));
        Assert.IsFalse(_approvals.TryComplete(card.ApprovalId, "bob", approve: true));
        await run;

        Assert.AreEqual(1, _calls);
        Assert.AreEqual(card.Arguments["order_id"]?.ToString(), _received.OrderId.ToString());
        Assert.AreEqual(card.Arguments["reason"]?.ToString(), _received.Reason);
        Assert.AreEqual("approved", _sink.Events.OfType<ToolCallEvent>().Single().Decision);
        Assert.IsTrue(_sink.Events.OfType<ToolResultEvent>().Single().Ok);
    }

    [TestMethod]
    public async Task ConfirmRequired_HasToolArgsAndExpiry()
    {
        var expected = _time.GetUtcNow() + TimeSpan.FromSeconds(300);
        var (run, card) = StartTurn(TestContext.CancellationToken);

        Assert.AreEqual("cancel_order", card.Tool);
        Assert.AreEqual("7", card.Arguments["order_id"]?.ToString());
        Assert.AreEqual("duplicate", card.Arguments["reason"]?.ToString());
        Assert.AreEqual(expected, card.ExpiresAt);

        Assert.IsTrue(_approvals.TryComplete(card.ApprovalId, "bob", approve: false));
        await run;
    }

    [TestMethod]
    public async Task SecondPendingInConversation_ToolNotInvoked()
    {
        var first = _approvals.Create("bob", Conversation, "call-0", "cancel_order", new Dictionary<string, object?>());

        await Run(_sink, TestContext.CancellationToken);

        Assert.IsEmpty(_sink.Events.OfType<ConfirmRequiredEvent>());
        AssertNotApproved();
        Assert.IsTrue(_approvals.TryComplete(first.Id, "bob", approve: false));
    }

    [TestMethod]
    public async Task CardNotDelivered_ToolNotInvoked_ConversationNotBlocked()
    {
        var sink = new NoCardSink(_sink);

        await Run(sink, TestContext.CancellationToken);

        AssertNotApproved();
        Assert.IsFalse(_approvals.TryComplete(sink.ApprovalId, "bob", approve: true));
        _approvals.Create("bob", Conversation, "call-0", "cancel_order", new Dictionary<string, object?>());
    }

    private sealed class ListLogger : ILogger<StoreApprovalGate>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }

    private sealed class NoCardSink(IChatEventSink inner) : IChatEventSink
    {
        public Guid ApprovalId { get; private set; }

        public ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
        {
            if (e is ConfirmRequiredEvent card)
            {
                ApprovalId = card.ApprovalId;
                throw new IOException("broken pipe");
            }

            return inner.WriteAsync(e, ct);
        }
    }
}
