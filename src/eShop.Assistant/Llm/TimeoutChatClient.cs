using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

/// <summary>
/// Bounds each model call, from the request to the end of its stream, and ends it with <see cref="TimeoutException"/>.
/// The Anthropic SDK timeout does not cover a response body that stalls in the middle of a stream.
/// Time between calls, such as the wait for an approval, does not count.
/// </summary>
public sealed class TimeoutChatClient(IChatClient inner, TimeSpan timeout, TimeProvider time) : DelegatingChatClient(inner)
{
    public TimeSpan Timeout => timeout;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var limit = new CancellationTokenSource(timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await base.GetResponseAsync(messages, options, linked.Token);
        }
        catch (OperationCanceledException ex) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw TimedOut(ex);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var limit = new CancellationTokenSource(timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        await using var updates = base.GetStreamingResponseAsync(messages, options, linked.Token)
            .GetAsyncEnumerator(linked.Token);

        while (true)
        {
            // A yield is not allowed inside a try with a catch, so only the read is guarded.
            try
            {
                if (!await updates.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (OperationCanceledException ex) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw TimedOut(ex);
            }

            yield return updates.Current;
        }
    }

    private TimeoutException TimedOut(Exception inner) =>
        new($"The model call took longer than {timeout.TotalSeconds} seconds.", inner);
}
