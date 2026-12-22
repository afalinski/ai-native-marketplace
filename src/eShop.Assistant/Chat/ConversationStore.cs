using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Chat;

/// <summary>Keeps the last messages of each conversation in memory, per user.</summary>
public sealed class ConversationStore(IOptions<AssistantOptions> options)
{
    private readonly ConcurrentDictionary<(string Sub, string Id), List<ChatMessage>> _conversations = new();

    public string GetOrCreate(string sub, string? conversationId)
    {
        if (string.IsNullOrEmpty(conversationId))
        {
            return Guid.NewGuid().ToString("N");
        }

        if (conversationId.Length > 64 || !conversationId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("The conversation id is not valid.", nameof(conversationId));
        }

        return conversationId;
    }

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

            // Never start a window inside a tool exchange: the API rejects orphan tool results.
            var lead = list.FindIndex(m => m.Role == ChatRole.User);
            list.RemoveRange(0, lead < 0 ? list.Count : lead);
        }
    }
}
