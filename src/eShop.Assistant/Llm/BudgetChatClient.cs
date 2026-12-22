using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

/// <summary>Counts model calls and tokens per user message and refuses the call that would go over the limit.</summary>
public sealed class BudgetChatClient(IChatClient inner, int maxCalls, int tokenBudget) : DelegatingChatClient(inner)
{
    private readonly object _gate = new();
    private int _calls;
    private long _tokens;

    /// <summary>The tokens counted in this turn.</summary>
    public long Tokens
    {
        get
        {
            lock (_gate)
            {
                return _tokens;
            }
        }
    }

    public void ResetTurn()
    {
        lock (_gate)
        {
            _calls = 0;
            _tokens = 0;
        }
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Reserve();
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        AddTokens(response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Reserve();
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            foreach (var usage in update.Contents.OfType<UsageContent>())
            {
                AddTokens(usage.Details);
            }

            yield return update;
        }
    }

    private void Reserve()
    {
        lock (_gate)
        {
            if (_calls >= maxCalls)
            {
                throw new TurnLimitExceededException("model_calls");
            }

            if (_tokens >= tokenBudget)
            {
                throw new TurnLimitExceededException("tokens");
            }

            _calls++;
        }
    }

    private void AddTokens(UsageDetails? usage)
    {
        if (usage is null)
        {
            return;
        }

        var total = usage.TotalTokenCount ?? (usage.InputTokenCount ?? 0) + (usage.OutputTokenCount ?? 0);
        lock (_gate)
        {
            _tokens += total;
        }
    }
}
