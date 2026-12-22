#nullable enable
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using eShop.Assistant;
using eShop.Assistant.Llm;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.UnitTests.Llm;

/// <summary>
/// The real Anthropic SDK and its IChatClient adapter, built as the host builds them, over a fake HTTP transport.
/// The responses are hand-written in the documented Messages API streaming format
/// (https://platform.claude.com/docs/en/build-with-claude/streaming); nothing here comes from a real model.
/// </summary>
[TestClass]
public class AnthropicContractTests
{
    public TestContext TestContext { get; set; } = null!;

    // message_start reports the input and a first output count; the count in message_delta is cumulative.
    private const string ToolUseResponse =
        """
        event: message_start
        data: {"type":"message_start","message":{"id":"msg_01","type":"message","role":"assistant","model":"claude-test-model","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":472,"output_tokens":2}}}

        event: content_block_start
        data: {"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_01","name":"get_order","input":{}}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":""}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"order_"}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"id\": 9002}"}}

        event: content_block_stop
        data: {"type":"content_block_stop","index":0}

        event: message_delta
        data: {"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":89}}

        event: message_stop
        data: {"type":"message_stop"}


        """;

    private const string TextResponse =
        """
        event: message_start
        data: {"type":"message_start","message":{"id":"msg_02","type":"message","role":"assistant","model":"claude-test-model","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":600,"output_tokens":1}}}

        event: content_block_start
        data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Order 9002 "}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"is submitted."}}

        event: content_block_stop
        data: {"type":"content_block_stop","index":0}

        event: message_delta
        data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":15}}

        event: message_stop
        data: {"type":"message_stop"}


        """;

    private static readonly AssistantOptions Options = new()
    {
        AnthropicApiKey = "test-key-not-real",
        Model = "claude-test-model",
        MaxModelCalls = 8,
        TokenBudget = 30_000,
        MaxOutputTokens = 777,
        ModelCallTimeoutSeconds = 30,
    };

    private sealed class FakeAnthropic(params string[] responses) : HttpMessageHandler
    {
        private readonly Queue<string> _responses = new(responses);

        public List<JsonElement> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.AreEqual("/v1/messages", request.RequestUri!.AbsolutePath);
            Requests.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_responses.Dequeue(), Encoding.UTF8, "text/event-stream"),
            };
        }
    }

    private sealed record Turn(
        FakeAnthropic Api, BudgetChatClient Budget, List<ChatResponseUpdate> Updates, List<int> Asked);

    private async Task<Turn> RunAsync(string firstResponse = ToolUseResponse)
    {
        var api = new FakeAnthropic(firstResponse, TextResponse);
        using var http = new HttpClient(api);
        var asked = new List<int>();
        var tool = AIFunctionFactory.Create((int order_id) =>
        {
            asked.Add(order_id);
            return "status Submitted";
        }, "get_order", "Get one order.");
        var model = AnthropicModel.Create(Options, TimeProvider.System, http);
        var client = ChatPipeline.Build(model, Options, [], out var budget);

        var updates = await client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "status of order 9002?")],
            new ChatOptions { Tools = [tool], MaxOutputTokens = Options.MaxOutputTokens },
            TestContext.CancellationToken).ToListAsync(TestContext.CancellationToken);

        return new Turn(api, budget, updates, asked);
    }

    [TestMethod]
    public async Task ToolUse_IsParsedInvokedAndItsResultSentBack()
    {
        var turn = await RunAsync();

        CollectionAssert.AreEqual(new[] { 9002 }, turn.Asked);
        Assert.HasCount(2, turn.Api.Requests);
        var content = turn.Api.Requests[1].GetProperty("messages").EnumerateArray()
            .SelectMany(m => m.GetProperty("content").EnumerateArray()).ToList();
        var use = content.Single(c => c.GetProperty("type").GetString() == "tool_use");
        Assert.AreEqual("toolu_01", use.GetProperty("id").GetString());
        Assert.AreEqual(9002, use.GetProperty("input").GetProperty("order_id").GetInt32());
        var result = content.Single(c => c.GetProperty("type").GetString() == "tool_result");
        Assert.AreEqual("toolu_01", result.GetProperty("tool_use_id").GetString());
        Assert.Contains("status Submitted", result.GetProperty("content").GetRawText());
        Assert.AreEqual("Order 9002 is submitted.", string.Concat(turn.Updates.Select(u => u.Text)));
    }

    [TestMethod]
    public async Task Requests_CarryTheConfiguredModelAndMaxTokens()
    {
        var turn = await RunAsync();

        foreach (var request in turn.Api.Requests)
        {
            Assert.AreEqual("claude-test-model", request.GetProperty("model").GetString());
            Assert.AreEqual(777, request.GetProperty("max_tokens").GetInt32());
            Assert.IsTrue(request.GetProperty("stream").GetBoolean());
        }
    }

    // The open question was whether BudgetChatClient, which adds up every UsageContent of a stream, counts the
    // input or the first output twice. It does not: the adapter reports usage once per model call.
    [TestMethod]
    [DataRow(false, DisplayName = "message_delta with output_tokens only")]
    [DataRow(true, DisplayName = "message_delta that repeats input_tokens")]
    public async Task Usage_IsReportedOncePerCall_InputPlusFinalOutput_SoTheBudgetDoesNotOverCount(bool repeatsInput)
    {
        var first = repeatsInput
            ? ToolUseResponse.Replace("\"usage\":{\"output_tokens\":89}", "\"usage\":{\"input_tokens\":472,\"output_tokens\":89}")
            : ToolUseResponse;

        Assert.AreEqual(repeatsInput, first != ToolUseResponse);
        var turn = await RunAsync(first);

        var usages = turn.Updates.SelectMany(u => u.Contents).OfType<UsageContent>()
            .Select(u => (u.Details.InputTokenCount, u.Details.OutputTokenCount, u.Details.TotalTokenCount))
            .ToList();
        CollectionAssert.AreEqual(
            new (long?, long?, long?)[] { (472, 89, 561), (600, 15, 615) }, usages);
        Assert.AreEqual(561 + 615, turn.Budget.Tokens);
    }
}
