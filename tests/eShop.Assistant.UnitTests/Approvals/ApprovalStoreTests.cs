#nullable enable
using System.Text.Json;
using eShop.Assistant;
using eShop.Assistant.Approvals;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Approvals;

[TestClass]
public class ApprovalStoreTests
{
    public TestContext TestContext { get; set; } = null!;

    private readonly FakeTimeProvider _time = new();
    private readonly ApprovalStore _store;

    public ApprovalStoreTests() =>
        _store = new ApprovalStore(_time, Options.Create(new AssistantOptions { ApprovalTimeoutSeconds = 300 }));

    private static Dictionary<string, object?> Args(object? orderId = null, object? reason = null) => new()
    {
        ["order_id"] = orderId ?? 42,
        ["reason"] = reason ?? "duplicate",
    };

    private PendingApproval Create(string sub = "sub-1", string conversationId = "conv-1", Dictionary<string, object?>? args = null) =>
        _store.Create(sub, conversationId, "call-1", "cancel_order", args ?? Args());

    private bool Consume(string sub = "sub-1", string tool = "cancel_order", int orderId = 42, string reason = "duplicate",
        string conversationId = "conv-1", string toolCallId = "call-1") =>
        _store.TryConsumeForElicitation(sub, conversationId, toolCallId, tool, orderId, reason);

    private Task<bool> Wait(PendingApproval approval) => _store.WaitAsync(approval.Id, TestContext.CancellationToken);

    private void Expire() => _time.Advance(TimeSpan.FromSeconds(300));

    [TestMethod]
    public async Task Approve_WaitReturnsTrue()
    {
        var approval = Create();
        var wait = Wait(approval);
        Assert.IsFalse(wait.IsCompleted);

        Assert.IsTrue(_store.TryComplete(approval.Id, "sub-1", approve: true));

        Assert.IsTrue(await wait);
    }

    [TestMethod]
    public async Task Deny_WaitReturnsFalse()
    {
        var approval = Create();
        var wait = Wait(approval);

        Assert.IsTrue(_store.TryComplete(approval.Id, "sub-1", approve: false));

        Assert.IsFalse(await wait);
        Assert.IsFalse(Consume());
    }

    [TestMethod]
    public async Task Expiry_WaitReturnsFalse()
    {
        var approval = Create();
        var wait = Wait(approval);
        _time.Advance(TimeSpan.FromSeconds(299));
        Assert.IsFalse(wait.IsCompleted);

        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.IsFalse(await wait);
        Assert.IsFalse(_store.TryComplete(approval.Id, "sub-1", approve: true));
    }

    [TestMethod]
    public void Expiry_WithoutWaiter_CannotComplete()
    {
        var approval = Create();

        Expire();

        Assert.IsFalse(_store.TryComplete(approval.Id, "sub-1", approve: true));
    }

    [TestMethod]
    public async Task Cancellation_WaitReturnsFalse()
    {
        var approval = Create();
        using var cts = new CancellationTokenSource();
        var wait = _store.WaitAsync(approval.Id, cts.Token);

        await cts.CancelAsync();

        Assert.IsFalse(await wait);
        Assert.IsFalse(_store.TryComplete(approval.Id, "sub-1", approve: true));
        Create();
    }

    [TestMethod]
    public void OtherUser_CannotComplete()
    {
        var approval = Create();

        Assert.IsFalse(_store.TryComplete(approval.Id, "sub-2", approve: true));
        Assert.IsFalse(_store.TryComplete(Guid.NewGuid(), "sub-1", approve: true));

        Assert.IsTrue(_store.TryComplete(approval.Id, "sub-1", approve: true));
        Assert.IsFalse(_store.TryComplete(approval.Id, "sub-1", approve: false));
    }

    [TestMethod]
    public async Task OtherConversation_CannotComplete()
    {
        var first = Create(conversationId: "conv-1");
        var second = Create(conversationId: "conv-2", args: Args(orderId: 43));
        var secondWait = Wait(second);

        Assert.IsTrue(_store.TryComplete(first.Id, "sub-1", approve: true));

        Assert.IsFalse(secondWait.IsCompleted);
        Assert.IsFalse(Consume(orderId: 43));
        Assert.IsTrue(_store.TryComplete(second.Id, "sub-1", approve: false));
        Assert.IsFalse(await secondWait);
    }

    [TestMethod]
    public void SecondPendingInConversation_Throws()
    {
        Create();

        Assert.ThrowsExactly<InvalidOperationException>(() => Create());

        // Another user's conversation with the same id is a different conversation.
        Create(sub: "sub-2");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Answered_DoesNotBlockConversation(bool approve)
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve);

        Create();
    }

    [TestMethod]
    public void Expired_DoesNotBlockConversation()
    {
        Create();
        Expire();

        Create();
    }

    [TestMethod]
    public void Consume_MatchesOnce()
    {
        var approval = Create();
        Assert.IsFalse(Consume(), "not yet approved");
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsTrue(Consume());
        Assert.IsFalse(Consume());
    }

    [TestMethod]
    public void Consume_SurvivesLaterCreate()
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Create(conversationId: "conv-2", args: Args(orderId: 43));

        Assert.IsTrue(Consume());
    }

    [TestMethod]
    public void Consume_OtherOrderOrReason_False()
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsFalse(Consume(orderId: 43));
        Assert.IsFalse(Consume(reason: "Duplicate"));
        Assert.IsFalse(Consume(sub: "sub-2"));
        Assert.IsFalse(Consume(tool: "get_order"));
        Assert.IsTrue(Consume());
    }

    [TestMethod]
    public void Consume_OtherToolCallOrConversation_False()
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        // The same user, tool, order and reason, but not the call the user saw.
        Assert.IsFalse(Consume(toolCallId: "call-2"));
        // Tool call ids are only unique per model answer in scripted mode, so the conversation counts too.
        Assert.IsFalse(Consume(conversationId: "conv-2"));
        Assert.IsTrue(Consume());
    }

    [TestMethod]
    public void Consume_Expired_False()
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Expire();

        Assert.IsFalse(Consume());
    }

    [TestMethod]
    [DataRow("42")]
    [DataRow("\"42\"")]
    public void Consume_JsonElementArgs_Matches(string orderIdJson)
    {
        var approval = Create(args: Args(
            orderId: JsonSerializer.Deserialize<JsonElement>(orderIdJson),
            reason: JsonSerializer.Deserialize<JsonElement>("\"duplicate\"")));
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsTrue(Consume());
    }

    [TestMethod]
    public void Consume_LongOrderId_Matches()
    {
        var approval = Create(args: Args(orderId: 42L));
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsTrue(Consume());
    }

    [TestMethod]
    public void Consume_UnusableArgs_False()
    {
        var approval = Create(args: new() { ["order_id"] = "forty-two" });
        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsFalse(Consume());
    }

    [TestMethod]
    public async Task CancelledWaitAfterApproval_ReturnsFalseAndCannotConsume()
    {
        var approval = Create();
        _store.TryComplete(approval.Id, "sub-1", approve: true);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        Assert.IsFalse(await _store.WaitAsync(approval.Id, cts.Token));
        Assert.IsFalse(Consume());
    }

    [TestMethod]
    public async Task TimedOutWait_CannotCompleteLater()
    {
        // The timer can fire while the wall clock is still short of the expiry time.
        var store = new ApprovalStore(new LaggingClock(_time), Options.Create(new AssistantOptions { ApprovalTimeoutSeconds = 300 }));
        var approval = store.Create("sub-1", "conv-1", "call-1", "cancel_order", Args());
        var wait = store.WaitAsync(approval.Id, TestContext.CancellationToken);

        Expire();

        Assert.IsFalse(await wait);
        Assert.IsFalse(store.TryComplete(approval.Id, "sub-1", approve: true));
    }

    [TestMethod]
    public void StoredArgs_CannotBeChanged()
    {
        var approval = Create();

        Assert.ThrowsExactly<NotSupportedException>(() => ((IDictionary<string, object?>)approval.Args)["order_id"] = 43);
    }

    [TestMethod]
    public void StoredArgs_OutliveTheirJsonDocument()
    {
        PendingApproval approval;
        using (var document = JsonDocument.Parse("""{"order_id":42,"reason":"duplicate"}"""))
        {
            approval = Create(args: Args(document.RootElement.GetProperty("order_id"), document.RootElement.GetProperty("reason")));
        }

        _store.TryComplete(approval.Id, "sub-1", approve: true);

        Assert.IsTrue(Consume());
    }

    private sealed class LaggingClock(TimeProvider timers) : TimeProvider
    {
        private readonly DateTimeOffset _now = timers.GetUtcNow();

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            timers.CreateTimer(callback, state, dueTime, period);
    }
}
