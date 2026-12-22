using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

/// <summary>Plays a fixed script, one turn per model call. Used by tests and the no-key demo mode.</summary>
public sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<ScriptedTurn> _turns;
    private readonly UsageDetails _usage;
    private readonly List<IReadOnlyList<ChatMessage>> _requests = [];
    private readonly List<ChatOptions?> _options = [];
    private int _callCounter;

    public ScriptedChatClient(IEnumerable<ScriptedTurn> turns, UsageDetails? usagePerCall = null)
    {
        _turns = new Queue<ScriptedTurn>(turns);
        _usage = usagePerCall ?? new UsageDetails { InputTokenCount = 100, OutputTokenCount = 50 };
    }

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Requests => _requests;

    public IReadOnlyList<ChatOptions?> Options => _options;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var contents = NextTurn(messages, options);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            Usage = Copy(_usage),
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var contents = NextTurn(messages, options);
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate(ChatRole.Assistant, contents);
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(Copy(_usage))]);
        await Task.CompletedTask;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private List<AIContent> NextTurn(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        lock (_requests)
        {
            // Copy: function invocation appends to the same list on later calls.
            _requests.Add(messages.ToList());
            _options.Add(options);
            var turn = _turns.Count > 0 ? _turns.Dequeue() : null;
            return turn switch
            {
                CallTurn c => [new FunctionCallContent($"call_{++_callCounter}", c.Tool, new Dictionary<string, object?>(c.Args))],
                CallsTurn m => m.Items
                    .Select(c => (AIContent)new FunctionCallContent($"call_{++_callCounter}", c.Tool, new Dictionary<string, object?>(c.Args)))
                    .ToList(),
                SayTurn s => [new TextContent(s.Text)],
                _ => [new TextContent("[script finished]")],
            };
        }
    }

    private static UsageDetails Copy(UsageDetails u) => new()
    {
        InputTokenCount = u.InputTokenCount,
        OutputTokenCount = u.OutputTokenCount,
        TotalTokenCount = u.TotalTokenCount,
    };
}
