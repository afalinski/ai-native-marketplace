#nullable enable
using System.Linq;
using eShop.Assistant.Llm;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.UnitTests.Llm;

[TestClass]
public class BudgetChatClientTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly ChatMessage[] Hello = [new(ChatRole.User, "hello")];

    private static ScriptedChatClient Script(int turns, UsageDetails? usage = null) =>
        new(Enumerable.Range(0, turns).Select(_ => ScriptedTurn.Say("x")), usage);

    [TestMethod]
    public async Task NinthCall_Throws_ModelCalls()
    {
        using var budget = new BudgetChatClient(Script(10), maxCalls: 8, tokenBudget: 1_000_000);

        for (var i = 0; i < 8; i++)
        {
            await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        }

        var ex = await Assert.ThrowsExactlyAsync<TurnLimitExceededException>(
            () => budget.GetResponseAsync(Hello, null, TestContext.CancellationToken));
        Assert.AreEqual("model_calls", ex.Limit);
    }

    [TestMethod]
    public async Task TokenBudgetExceeded_NextCallThrows_Tokens()
    {
        var usage = new UsageDetails { InputTokenCount = 400, OutputTokenCount = 100, TotalTokenCount = 500 };
        using var budget = new BudgetChatClient(Script(10, usage), maxCalls: 8, tokenBudget: 1_000);

        await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);

        var ex = await Assert.ThrowsExactlyAsync<TurnLimitExceededException>(
            () => budget.GetResponseAsync(Hello, null, TestContext.CancellationToken));
        Assert.AreEqual("tokens", ex.Limit);
    }

    [TestMethod]
    public async Task TokenBudgetExceeded_CountsStreamingUsage()
    {
        var usage = new UsageDetails { TotalTokenCount = 1_000 };
        using var budget = new BudgetChatClient(Script(10, usage), maxCalls: 8, tokenBudget: 1_000);

        await foreach (var _ in budget.GetStreamingResponseAsync(Hello, null, TestContext.CancellationToken))
        {
        }

        var ex = await Assert.ThrowsExactlyAsync<TurnLimitExceededException>(async () =>
        {
            await foreach (var _ in budget.GetStreamingResponseAsync(Hello, null, TestContext.CancellationToken))
            {
            }
        });
        Assert.AreEqual("tokens", ex.Limit);
    }

    [TestMethod]
    public async Task ResetTurn_ClearsCounters()
    {
        using var budget = new BudgetChatClient(Script(10), maxCalls: 2, tokenBudget: 1_000_000);
        await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);
        await Assert.ThrowsExactlyAsync<TurnLimitExceededException>(
            () => budget.GetResponseAsync(Hello, null, TestContext.CancellationToken));

        budget.ResetTurn();

        await budget.GetResponseAsync(Hello, null, TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task Pipeline_DoesNotRunToolsConcurrently()
    {
        var log = new List<string>();
        var lockObj = new object();
        async Task<string> Run(string name)
        {
            lock (lockObj) { log.Add($"start {name}"); }
            await Task.Delay(50, TestContext.CancellationToken);
            lock (lockObj) { log.Add($"end {name}"); }
            return name;
        }

        var toolA = AIFunctionFactory.Create(() => Run("a"), "tool_a");
        var toolB = AIFunctionFactory.Create(() => Run("b"), "tool_b");
        var model = new ScriptedChatClient(
        [
            ScriptedTurn.Calls(
                ("tool_a", new Dictionary<string, object?>()),
                ("tool_b", new Dictionary<string, object?>())),
            ScriptedTurn.Say("done"),
        ]);
        var options = new AssistantOptions { MaxModelCalls = 8, TokenBudget = 30_000 };

        using var pipeline = ChatPipeline.Build(model, options, [toolA, toolB], out _);
        var response = await pipeline.GetResponseAsync(Hello, null, TestContext.CancellationToken);

        Assert.AreEqual("done", response.Text);
        CollectionAssert.AreEqual(new[] { "start a", "end a", "start b", "end b" }, log);
        // Hidden tools are invocable but not advertised to the model.
        Assert.IsTrue(model.Options.All(o => o?.Tools is null || o.Tools.Count == 0));
    }

    [TestMethod]
    public async Task Pipeline_CountsEveryModelCall()
    {
        var tool = AIFunctionFactory.Create(() => "ok", "tool_a");
        var model = new ScriptedChatClient(Enumerable.Range(0, 20).Select(_ =>
            ScriptedTurn.Call("tool_a", new Dictionary<string, object?>())));
        var options = new AssistantOptions { MaxModelCalls = 3, TokenBudget = 30_000 };

        using var pipeline = ChatPipeline.Build(model, options, [tool], out var budget);

        var ex = await Assert.ThrowsExactlyAsync<TurnLimitExceededException>(
            () => pipeline.GetResponseAsync(Hello, null, TestContext.CancellationToken));
        Assert.AreEqual("model_calls", ex.Limit);
        Assert.HasCount(3, model.Requests);
        Assert.IsNotNull(budget);
    }
}
