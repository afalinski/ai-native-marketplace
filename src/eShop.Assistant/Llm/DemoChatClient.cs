using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

/// <summary>
/// Scripted demo model, created per request (scoped). The script is picked from the user's message
/// on the first model call and then played turn by turn.
/// </summary>
public sealed class DemoChatClient : IChatClient
{
    private ScriptedChatClient? _inner;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        return Inner(list).GetResponseAsync(list, options, cancellationToken);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        return Inner(list).GetStreamingResponseAsync(list, options, cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private ScriptedChatClient Inner(IReadOnlyList<ChatMessage> messages)
    {
        if (_inner is null)
        {
            var lastUser = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            _inner = new ScriptedChatClient(DemoScripts.For(lastUser));
        }

        return _inner;
    }
}
