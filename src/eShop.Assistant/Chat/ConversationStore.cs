using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Chat;

/// <summary>
/// Keeps the last messages of each conversation in memory, per user. Bounded: a user has at most
/// <c>MaxConversationsPerUser</c> conversations, and one that is idle for <c>ConversationIdleMinutes</c> is gone.
/// Every write evicts, the least recently used first. Thread-safe.
/// </summary>
public sealed class ConversationStore(IOptions<AssistantOptions> options, TimeProvider time)
{
    private const int MaxIdLength = 64;

    private sealed class Conversation
    {
        public List<ChatMessage> Messages { get; } = [];
        public DateTimeOffset UsedAt { get; set; }

        // Orders uses that the clock cannot tell apart.
        public long Use { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<(string Sub, string Id), Conversation> _conversations = [];
    private long _uses;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _conversations.Count;
            }
        }
    }

    /// <summary>The one rule for conversation ids: a new one when there is none, otherwise the given one if it is valid.</summary>
    public static string ResolveId(string? conversationId)
    {
        if (string.IsNullOrEmpty(conversationId))
        {
            return Guid.NewGuid().ToString("N");
        }

        if (conversationId.Length > MaxIdLength || !conversationId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("The conversation id is not valid.", nameof(conversationId));
        }

        return conversationId;
    }

    /// <summary>Opens the conversation of this user. The same id of another user is another conversation.</summary>
    public string GetOrCreate(string sub, string? conversationId)
    {
        var id = ResolveId(conversationId);
        lock (_lock)
        {
            Open(sub, id);
        }

        return id;
    }

    public IReadOnlyList<ChatMessage> History(string sub, string conversationId)
    {
        lock (_lock)
        {
            if (!_conversations.TryGetValue((sub, conversationId), out var conversation) || IsIdle(conversation))
            {
                return [];
            }

            Touch(conversation);
            return conversation.Messages.ToList();
        }
    }

    public void Append(string sub, string conversationId, IEnumerable<ChatMessage> messages)
    {
        lock (_lock)
        {
            var list = Open(sub, conversationId).Messages;
            list.AddRange(messages);
            var extra = list.Count - options.Value.HistoryMessages;
            if (extra > 0)
            {
                list.RemoveRange(0, extra);
            }

            // Never start a window inside a tool exchange: the API rejects orphan tool results.
            var lead = list.FindIndex(m => m.Role == ChatRole.User);
            list.RemoveRange(0, lead < 0 ? list.Count : lead);
        }
    }

    // Under the lock. Returns the conversation, made if needed, and evicts what no longer fits.
    private Conversation Open(string sub, string id)
    {
        foreach (var (key, idle) in _conversations)
        {
            if (IsIdle(idle))
            {
                _conversations.Remove(key);
            }
        }

        if (!_conversations.TryGetValue((sub, id), out var conversation))
        {
            var mine = _conversations.Where(c => c.Key.Sub == sub).OrderBy(c => c.Value.UsedAt).ThenBy(c => c.Value.Use)
                .Select(c => c.Key).ToList();
            foreach (var key in mine.Take(mine.Count - options.Value.MaxConversationsPerUser + 1))
            {
                _conversations.Remove(key);
            }

            _conversations.Add((sub, id), conversation = new Conversation());
        }

        Touch(conversation);
        return conversation;
    }

    private void Touch(Conversation conversation)
    {
        conversation.UsedAt = time.GetUtcNow();
        conversation.Use = ++_uses;
    }

    private bool IsIdle(Conversation conversation) =>
        time.GetUtcNow() - conversation.UsedAt >= TimeSpan.FromMinutes(options.Value.ConversationIdleMinutes);
}
