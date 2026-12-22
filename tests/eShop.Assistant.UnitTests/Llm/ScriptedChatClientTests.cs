#nullable enable
using System.Linq;
using eShop.Assistant.Llm;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.UnitTests.Llm;

[TestClass]
public class ScriptedChatClientTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly ChatMessage[] Hello = [new(ChatRole.User, "hello")];

    [TestMethod]
    public async Task ReturnsTurnsInOrder()
    {
        var client = new ScriptedChatClient(
        [
            ScriptedTurn.Call("get_order", new Dictionary<string, object?> { ["orderId"] = 7 }),
            ScriptedTurn.Call("get_order", new Dictionary<string, object?> { ["orderId"] = 8 }),
            ScriptedTurn.Say("done"),
        ]);

        var first = await client.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        var second = await client.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        var third = await client.GetResponseAsync(Hello, null, TestContext.CancellationToken);

        var call1 = first.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Single();
        var call2 = second.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Single();
        Assert.AreEqual("get_order", call1.Name);
        Assert.AreEqual(7, call1.Arguments!["orderId"]);
        Assert.AreEqual(8, call2.Arguments!["orderId"]);
        Assert.AreNotEqual(call1.CallId, call2.CallId);
        Assert.IsFalse(string.IsNullOrEmpty(call1.CallId));
        Assert.AreEqual("done", third.Text);
    }

    [TestMethod]
    public async Task RecordsMessagesAndOptions()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("a"), ScriptedTurn.Say("b")]);
        var messages = new List<ChatMessage> { new(ChatRole.User, "one") };
        var options = new ChatOptions { MaxOutputTokens = 1024 };

        await client.GetResponseAsync(messages, options, TestContext.CancellationToken);
        messages.Add(new ChatMessage(ChatRole.Assistant, "a"));
        await client.GetResponseAsync(messages, null, TestContext.CancellationToken);

        Assert.HasCount(2, client.Requests);
        Assert.HasCount(1, client.Requests[0]);
        Assert.HasCount(2, client.Requests[1]);
        Assert.AreSame(options, client.Options[0]);
        Assert.IsNull(client.Options[1]);
    }

    [TestMethod]
    public async Task ReportsUsage()
    {
        var def = await new ScriptedChatClient([ScriptedTurn.Say("a")]).GetResponseAsync(Hello, null, TestContext.CancellationToken);
        Assert.AreEqual(100, def.Usage!.InputTokenCount);
        Assert.AreEqual(50, def.Usage.OutputTokenCount);

        var custom = new UsageDetails { InputTokenCount = 7, OutputTokenCount = 3 };
        var response = await new ScriptedChatClient([ScriptedTurn.Say("a")], custom).GetResponseAsync(Hello, null, TestContext.CancellationToken);
        Assert.AreEqual(7, response.Usage!.InputTokenCount);
        Assert.AreEqual(3, response.Usage.OutputTokenCount);
    }

    [TestMethod]
    public async Task Streaming_YieldsSameContent()
    {
        var client = new ScriptedChatClient(
        [
            ScriptedTurn.Call("find_orders", new Dictionary<string, object?> { ["status"] = "paid" }),
            ScriptedTurn.Say("hi there"),
        ]);

        var updates1 = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync(Hello, null, TestContext.CancellationToken))
        {
            updates1.Add(u);
        }
        var updates2 = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync(Hello, null, TestContext.CancellationToken))
        {
            updates2.Add(u);
        }

        var call = updates1.SelectMany(u => u.Contents).OfType<FunctionCallContent>().Single();
        Assert.AreEqual("find_orders", call.Name);
        Assert.AreEqual("paid", call.Arguments!["status"]);
        Assert.AreEqual("hi there", string.Concat(updates2.SelectMany(u => u.Contents).OfType<TextContent>().Select(t => t.Text)));
        Assert.IsTrue(updates2.SelectMany(u => u.Contents).OfType<UsageContent>().Any());
    }

    [TestMethod]
    public async Task ExhaustedScript_SaysFinished()
    {
        var client = new ScriptedChatClient([]);

        var response = await client.GetResponseAsync(Hello, null, TestContext.CancellationToken);

        Assert.AreEqual("[script finished]", response.Text);
    }

    [TestMethod]
    public async Task CancelledToken_Throws()
    {
        var client = new ScriptedChatClient([ScriptedTurn.Say("a")]);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => client.GetResponseAsync(Hello, null, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(Hello, null, cts.Token))
            {
            }
        });

        Assert.IsEmpty(client.Requests);
        var response = await client.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        Assert.AreEqual("a", response.Text);
    }
}
