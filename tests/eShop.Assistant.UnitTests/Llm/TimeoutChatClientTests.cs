#nullable enable

using eShop.Assistant.Llm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Llm;

[TestClass]
public class TimeoutChatClientTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly FakeTimeProvider _time = new();

    /// <summary>One update at once; the second one only when <see cref="Finish"/> completes.</summary>
    private sealed class GatedChatClient : IChatClient
    {
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            await Finish.Task.WaitAsync(cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "full"));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "first");
            await Finish.Task.WaitAsync(cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, "second");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    [TestMethod]
    public async Task Streaming_BodyStallsPastLimit_Throws()
    {
        using var client = new TimeoutChatClient(new GatedChatClient(), Limit, _time);
        await using var updates = client.GetStreamingResponseAsync([], cancellationToken: TestContext.CancellationToken)
            .GetAsyncEnumerator(TestContext.CancellationToken);
        Assert.IsTrue(await updates.MoveNextAsync());
        var next = updates.MoveNextAsync().AsTask();

        _time.Advance(Limit - TimeSpan.FromSeconds(1));
        Assert.IsFalse(next.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsExactlyAsync<TimeoutException>(() => next);
    }

    [TestMethod]
    public async Task NonStreaming_PastLimit_Throws()
    {
        using var client = new TimeoutChatClient(new GatedChatClient(), Limit, _time);
        var call = client.GetResponseAsync([], cancellationToken: TestContext.CancellationToken);

        _time.Advance(Limit);

        await Assert.ThrowsExactlyAsync<TimeoutException>(() => call);
    }

    [TestMethod]
    public async Task EachCall_GetsItsOwnLimit()
    {
        var inner = new GatedChatClient();
        inner.Finish.SetResult();
        using var client = new TimeoutChatClient(inner, Limit, _time);
        await client.GetResponseAsync([], cancellationToken: TestContext.CancellationToken);

        // Time between calls, such as the wait for an approval, does not count.
        _time.Advance(Limit + Limit);
        var response = await client.GetResponseAsync([], cancellationToken: TestContext.CancellationToken);
        var updates = await client.GetStreamingResponseAsync([], cancellationToken: TestContext.CancellationToken)
            .ToChatResponseAsync(TestContext.CancellationToken);

        Assert.AreEqual("full", response.Text);
        Assert.AreEqual("firstsecond", updates.Text);
    }

    [TestMethod]
    public async Task CallerCancellation_StaysCancellation()
    {
        using var client = new TimeoutChatClient(new GatedChatClient(), Limit, _time);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var call = client.GetResponseAsync([], cancellationToken: cts.Token);

        await cts.CancelAsync();

        try
        {
            await call;
            Assert.Fail("Expected a cancellation.");
        }
        catch (OperationCanceledException)
        {
        }
    }
}
