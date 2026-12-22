using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Approvals;

/// <summary>
/// In-memory approvals for destructive tool calls. An approval expires <c>ApprovalTimeoutSeconds</c> after its creation,
/// for the answer and for its use alike. Thread-safe.
/// </summary>
public sealed class ApprovalStore(TimeProvider time, IOptions<AssistantOptions> options)
{
    private enum State { Pending, Approved, Denied, Cancelled, Consumed }

    private sealed class Entry(PendingApproval approval)
    {
        public PendingApproval Approval { get; } = approval;
        public State State { get; set; }
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Entry> _entries = [];

    public PendingApproval Create(
        string sub, string conversationId, string toolCallId, string tool, IReadOnlyDictionary<string, object?> args,
        string? shownStatus = null)
    {
        lock (_lock)
        {
            // Sweep here so that the store does not grow without bound.
            foreach (var (id, entry) in _entries)
            {
                if (IsExpired(entry) || entry.State is not (State.Pending or State.Approved))
                {
                    _entries.Remove(id);
                }
            }

            if (_entries.Values.Any(e => e.State == State.Pending && e.Approval.Sub == sub && e.Approval.ConversationId == conversationId))
            {
                throw new InvalidOperationException("This conversation already has a pending approval.");
            }

            var approval = new PendingApproval(Guid.NewGuid(), sub, conversationId, toolCallId, tool, Snapshot(args),
                time.GetUtcNow() + TimeSpan.FromSeconds(options.Value.ApprovalTimeoutSeconds), shownStatus);
            _entries.Add(approval.Id, new Entry(approval));
            return approval;
        }
    }

    public bool TryComplete(Guid id, string sub, bool approve)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(id, out var entry) || entry.Approval.Sub != sub || entry.State != State.Pending || IsExpired(entry))
            {
                return false;
            }

            entry.State = approve ? State.Approved : State.Denied;
            entry.Answer.SetResult(approve);
            return true;
        }
    }

    public async Task<bool> WaitAsync(Guid id, CancellationToken ct)
    {
        Entry? entry;
        lock (_lock)
        {
            if (!_entries.TryGetValue(id, out entry))
            {
                return false;
            }
        }

        var remaining = entry.Approval.ExpiresAt - time.GetUtcNow();
        try
        {
            await entry.Answer.Task.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, time, ct);
        }
        catch (TimeoutException)
        {
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }

        lock (_lock)
        {
            // WaitAsync returns an answered task without looking at the token, so check it here. Nobody will run the tool
            // after a cancellation or a timeout, so the approval must not stay usable or open for an answer.
            if (ct.IsCancellationRequested || entry.State == State.Pending)
            {
                entry.State = State.Cancelled;
                entry.Answer.TrySetResult(false);
            }

            // An answer that arrived together with the timeout was accepted by TryComplete, so it counts.
            return entry.State is State.Approved or State.Consumed;
        }
    }

    /// <summary>Uses up the approval of exactly this call: same user, conversation, tool call, tool, order and reason.</summary>
    public bool TryConsumeForElicitation(string sub, string conversationId, string toolCallId, string tool, int orderId, string reason)
    {
        lock (_lock)
        {
            var entry = Unused(sub, conversationId, toolCallId, tool, orderId, reason);
            if (entry is null)
            {
                return false;
            }

            entry.State = State.Consumed;
            return true;
        }
    }

    /// <summary>The status on the card of the still unused approval of exactly this call, or null.</summary>
    public string? ShownStatus(string sub, string conversationId, string toolCallId, string tool, int orderId, string reason)
    {
        lock (_lock)
        {
            return Unused(sub, conversationId, toolCallId, tool, orderId, reason)?.Approval.ShownStatus;
        }
    }

    // Under the lock.
    private Entry? Unused(string sub, string conversationId, string toolCallId, string tool, int orderId, string reason) =>
        _entries.Values.FirstOrDefault(e =>
            e.State == State.Approved
            && !IsExpired(e)
            && e.Approval.Sub == sub
            && e.Approval.ConversationId == conversationId
            && e.Approval.ToolCallId == toolCallId
            && e.Approval.Tool == tool
            && OrderId(e.Approval.Args) == orderId
            && string.Equals(Reason(e.Approval.Args), reason, StringComparison.Ordinal));

    // What the user approves must not change or be disposed afterwards.
    private static ReadOnlyDictionary<string, object?> Snapshot(IReadOnlyDictionary<string, object?> args) =>
        new(args.ToDictionary(a => a.Key, a => a.Value is JsonElement e ? e.Clone() : a.Value));

    private bool IsExpired(Entry entry) => time.GetUtcNow() >= entry.Approval.ExpiresAt;

    // Tool arguments that come from the model are usually JsonElement values.
    internal static int? OrderId(IReadOnlyDictionary<string, object?> args) => args.GetValueOrDefault("order_id") switch
    {
        int i => i,
        long l and >= int.MinValue and <= int.MaxValue => (int)l,
        JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetInt32(out var i) => i,
        JsonElement { ValueKind: JsonValueKind.String } e
            when int.TryParse(e.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };

    internal static string? Reason(IReadOnlyDictionary<string, object?> args) => args.GetValueOrDefault("reason") switch
    {
        string s => s,
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
        _ => null,
    };
}
