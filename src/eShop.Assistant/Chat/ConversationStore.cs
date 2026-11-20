using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Chat;

/// <summary>Keeps the last messages of each conversation in memory, per user.</summary>
public sealed class ConversationStore(IOptions<AssistantOptions> options)
{
    private readonly ConcurrentDictionary<(string Sub, string Id), List<ChatMessage>> _conversations = new();

    public string GetOrCreate(string sub, string? conversationId) =>
        string.IsNullOrWhiteSpace(conversationId) ? Guid.NewGuid().ToString("N") : conversationId;

    public IReadOnlyList<ChatMessage> History(string sub, string conversationId)
    {
        if (!_conversations.TryGetValue((sub, conversationId), out var list))
        {
            return [];
        }

        lock (list)
        {
            return list.ToList();
        }
    }

    public void Append(string sub, string conversationId, IEnumerable<ChatMessage> messages)
    {
        var list = _conversations.GetOrAdd((sub, conversationId), _ => []);
        lock (list)
        {
            list.AddRange(messages);
            var extra = list.Count - options.Value.HistoryMessages;
            if (extra > 0)
            {
                list.RemoveRange(0, extra);
            }
        }
    }
}
