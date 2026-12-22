#nullable enable
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using eShop.Mcp.Ordering;
using eShop.Mcp.Tools;
using eShop.Tests.Shared;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace eShop.Mcp.FunctionalTests;

[Collection(McpDatabaseCollection.Name)]
public sealed class CancelOrderTests : IAsyncLifetime
{
    private const int AwaitingValidationOrder = 9002;
    private const int PaidOrder = 9003;

    private readonly McpDatabaseFixture _fixture;
    private readonly FakeOrderingCommands _ordering = new();
    private readonly List<McpClient> _clients = [];
    private McpServerFactory _factory = default!;

    public CancelOrderTests(McpDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync()
    {
        await _fixture.SeedAsync();
        _factory = new McpServerFactory(_fixture.ReadOnlyCatalogCs, _fixture.ReadOnlyOrderingCs, _ordering);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
        {
            await client.DisposeAsync();
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Accept_cancels_once_with_one_request_id()
    {
        ElicitRequestParams? asked = null;
        var client = await CreateClientAsync(request =>
        {
            asked = request;
            return Answer("accept", true);
        });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.False(isError);
        Assert.Equal("Order 9002 cancelled.", text);
        var call = Assert.Single(_ordering.Calls);
        Assert.Equal(AwaitingValidationOrder, call.OrderId);
        Assert.NotEqual(Guid.Empty, call.RequestId);
        Assert.Equal(CancelQuestions.First, asked!.Message);
        AssertFacts("AwaitingValidation", asked);
        Assert.Contains("confirm", asked.RequestedSchema!.Properties.Keys);
    }

    [Fact]
    public async Task CancelOrder_PassesCallerTokenToOrdering()
    {
        var client = await CreateClientAsync(_ => Answer("accept", true));

        await CancelAsync(client, AwaitingValidationOrder);

        var call = Assert.Single(_ordering.Calls);
        var forwarded = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(call.Token);
        Assert.Equal("test-user", forwarded.Subject);
        Assert.Contains(TestTokens.ResourceUrl, forwarded.Audiences);
    }

    [Fact]
    public async Task Decline_changes_nothing()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.False(isError);
        Assert.Equal("Not cancelled: the user did not confirm.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Cancel_action_changes_nothing()
    {
        var client = await CreateClientAsync(_ => Answer("cancel"));

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.False(isError);
        Assert.Equal("Not cancelled: the user did not confirm.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Accept_with_confirm_false_changes_nothing()
    {
        var client = await CreateClientAsync(_ => Answer("accept", false));

        var (text, _) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.Equal("Not cancelled: the user did not confirm.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Paid_order_is_refused_without_asking()
    {
        var asked = false;
        var client = await CreateClientAsync(_ =>
        {
            asked = true;
            return Answer("accept", true);
        });

        var (text, isError) = await CancelAsync(client, PaidOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled: A paid order cannot be cancelled.", text);
        Assert.False(asked);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Status_changed_to_paid_before_yes_is_refused()
    {
        var client = await CreateClientAsync(_ =>
        {
            // The order is paid while the user is deciding.
            _fixture.RunAdminSqlAsync("UPDATE ordering.orders SET \"OrderStatus\" = 'Paid' WHERE \"Id\" = 9002").GetAwaiter().GetResult();
            return Answer("accept", true);
        });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled: A paid order cannot be cancelled.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task No_elicitation_capability_refuses()
    {
        var client = await CreateClientAsync(handler: null);

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled: this client cannot ask the user for confirmation.", text);
        Assert.Empty(_ordering.Calls);
    }

    // A server must not send an elicitation mode that the client did not declare.
    [Fact]
    public async Task Url_only_elicitation_refuses()
    {
        var asked = false;
        var client = await CreateClientAsync(
            _ =>
            {
                asked = true;
                return Answer("accept", true);
            },
            new ElicitationCapability { Url = new UrlElicitationCapability() });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled: this client cannot ask the user for confirmation.", text);
        Assert.False(asked);
        Assert.Empty(_ordering.Calls);
    }

    // An empty elicitation capability means form mode (spec, backwards compatibility). The SDK client writes it as
    // {"form":{}}, so the request is rewritten on the way out to put a real {} on the wire.
    [Fact]
    public async Task Empty_elicitation_capability_is_asked()
    {
        var wire = new EmptyElicitationCapabilityHandler();
        var client = await CreateClientAsync(_ => Answer("accept", true), new ElicitationCapability(), wire);

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(wire.Rewritten > 0);
        Assert.False(isError, text);
        Assert.Single(_ordering.Calls);
    }

    [Fact]
    public async Task Api_failure_reports_not_cancelled_and_no_retry()
    {
        _ordering.Failure = new OrderingApiException("boom", 503);
        var client = await CreateClientAsync(_ => Answer("accept", true));

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled: Ordering service error (503). The order is unchanged.", text);
        Assert.Single(_ordering.Calls);
    }

    [Fact]
    public async Task Api_timeout_reports_not_cancelled_and_no_retry()
    {
        _ordering.Failure = new OrderingTimeoutException("timed out");
        var client = await CreateClientAsync(_ => Answer("accept", true));

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.True(isError);
        Assert.Equal("Not cancelled for sure: the Ordering service did not answer in time. The order may or may not be cancelled — check with get_order.", text);
        Assert.Single(_ordering.Calls);
    }

    [Fact]
    public async Task Long_reason_is_cut_and_quoted_in_the_question()
    {
        ElicitRequestParams? asked = null;
        var client = await CreateClientAsync(request =>
        {
            asked = request;
            return Answer("decline");
        });
        var reason = new string('x', 500);

        await client.CallToolAsync(
            "cancel_order",
            new Dictionary<string, object?> { ["order_id"] = AwaitingValidationOrder, ["reason"] = reason },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.EndsWith($"Reason: \"{new string('x', 200)}...\"", asked!.Message);
    }

    [Fact]
    public async Task Forged_accept_on_first_call_is_refused()
    {
        var asked = false;
        var client = await CreateClientAsync(_ =>
        {
            asked = true;
            return Answer("accept", true);
        });

        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, requestState: null);

        Assert.True(isError);
        Assert.Equal(MismatchText, text);
        Assert.False(asked);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Accept_for_other_order_is_refused()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));
        var stateForOrderA = _factory.Services.GetRequiredService<CancelConfirmation>().Protect(PaidOrder, "customer asked", "AwaitingValidation", Me);

        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, stateForOrderA);

        Assert.True(isError);
        Assert.Equal(MismatchText, text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Accept_with_garbage_state_is_refused()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));

        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, "not-a-valid-state");

        Assert.True(isError);
        Assert.Equal(MismatchText, text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task State_of_this_caller_is_accepted()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));

        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, StateFor(Me));

        Assert.False(isError, text);
        Assert.Single(_ordering.Calls);
    }

    [Theory]
    [InlineData("another-user", TestTokens.ClientId)]
    [InlineData("test-user", "another-client")]
    public async Task State_of_another_caller_is_refused(string sub, string clientId)
    {
        var client = await CreateClientAsync(_ => Answer("decline"));

        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, StateFor(new CancelCaller(sub, clientId)));

        Assert.True(isError);
        Assert.Equal(MismatchText, text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task State_is_used_only_once()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));
        var state = StateFor(Me);

        await CancelWithAnswerAsync(client, AwaitingValidationOrder, state);
        var (text, isError) = await CancelWithAnswerAsync(client, AwaitingValidationOrder, state);

        Assert.True(isError);
        Assert.Equal(MismatchText, text);
        Assert.Single(_ordering.Calls);
    }

    [Fact]
    public async Task Status_changed_before_yes_asks_again_and_does_not_apply_the_old_yes()
    {
        var questions = new List<ElicitRequestParams>();
        var client = await CreateClientAsync(request =>
        {
            questions.Add(request);
            if (questions.Count > 1)
            {
                return Answer("decline");
            }

            // The saga moves the order on while the user is deciding; it can still be cancelled.
            _fixture.RunAdminSqlAsync("UPDATE ordering.orders SET \"OrderStatus\" = 'StockConfirmed' WHERE \"Id\" = 9002").GetAwaiter().GetResult();
            return Answer("accept", true);
        });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.Equal(2, questions.Count);
        Assert.Equal(CancelQuestions.AfterStatusChange, questions[1].Message);
        AssertFacts("AwaitingValidation", questions[0]);
        AssertFacts("StockConfirmed", questions[1]);
        // The first answer was yes, so "did not confirm" would be false.
        Assert.True(isError);
        Assert.Equal("Not cancelled: the order status changed from AwaitingValidation to StockConfirmed and the new question was not confirmed.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task A_no_is_not_asked_again_when_the_status_changed()
    {
        var asked = 0;
        var client = await CreateClientAsync(_ =>
        {
            asked++;
            _fixture.RunAdminSqlAsync("UPDATE ordering.orders SET \"OrderStatus\" = 'StockConfirmed' WHERE \"Id\" = 9002").GetAwaiter().GetResult();
            return Answer("decline");
        });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.False(isError, text);
        Assert.Equal(1, asked);
        Assert.Equal("Not cancelled: the user did not confirm.", text);
        Assert.Empty(_ordering.Calls);
    }

    [Fact]
    public async Task Yes_to_the_new_status_cancels_once()
    {
        var asked = 0;
        var client = await CreateClientAsync(_ =>
        {
            if (++asked == 1)
            {
                _fixture.RunAdminSqlAsync("UPDATE ordering.orders SET \"OrderStatus\" = 'StockConfirmed' WHERE \"Id\" = 9002").GetAwaiter().GetResult();
            }

            return Answer("accept", true);
        });

        var (text, isError) = await CancelAsync(client, AwaitingValidationOrder);

        Assert.False(isError, text);
        Assert.Equal(2, asked);
        Assert.Single(_ordering.Calls);
    }

    [Fact]
    public async Task Cancel_tool_is_destructive()
    {
        var client = await CreateClientAsync(_ => Answer("decline"));

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var cancel = tools.Single(t => t.Name == "cancel_order");
        Assert.True(cancel.ProtocolTool.Annotations!.DestructiveHint);
        Assert.False(cancel.ProtocolTool.Annotations.ReadOnlyHint);
    }

    // The caller of every client that this class creates.
    private static readonly CancelCaller Me = new("test-user", TestTokens.ClientId);

    private string StateFor(CancelCaller caller) =>
        _factory.Services.GetRequiredService<CancelConfirmation>().Protect(AwaitingValidationOrder, "customer asked", "AwaitingValidation", caller);

    private const string MismatchText = "Not cancelled: confirmation is missing or does not match this order.";

    // Sends an accept in inputResponses by hand, as a buggy or malicious client could, with the given requestState.
    private static async Task<(string Text, bool IsError)> CancelWithAnswerAsync(McpClient client, int orderId, string? requestState)
    {
        var accept = new ElicitResult { Action = "accept", Content = new Dictionary<string, JsonElement> { ["confirm"] = JsonSerializer.SerializeToElement(true) } };
        var response = await client.CallToolAsync(
            new CallToolRequestParams
            {
                Name = "cancel_order",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["order_id"] = JsonSerializer.SerializeToElement(orderId),
                    ["reason"] = JsonSerializer.SerializeToElement("customer asked")
                },
                InputResponses = new Dictionary<string, InputResponse> { ["confirm"] = InputResponse.FromElicitResult(accept) },
                RequestState = requestState
            },
            TestContext.Current.CancellationToken);

        return (response.Content.OfType<TextContentBlock>().Single().Text, response.IsError == true);
    }

    private static ValueTask<ElicitResult> Answer(string action, bool? confirm = null)
    {
        var result = new ElicitResult { Action = action };
        if (confirm is not null)
        {
            result.Content = new Dictionary<string, JsonElement> { ["confirm"] = JsonSerializer.SerializeToElement(confirm.Value) };
        }

        return ValueTask.FromResult(result);
    }

    private sealed class EmptyElicitationCapabilityHandler : DelegatingHandler
    {
        public int Rewritten { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string sent = "\"elicitation\":{\"form\":{}}";
            if (request.Content is { } content && await content.ReadAsStringAsync(cancellationToken) is var body && body.Contains(sent))
            {
                var rewritten = new StringContent(body.Replace(sent, "\"elicitation\":{}"));
                rewritten.Headers.ContentType = content.Headers.ContentType;
                request.Content = rewritten;
                Rewritten++;
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    private static void AssertFacts(string status, ElicitRequestParams request) =>
        Assert.Equal(CancelQuestions.Facts(status), request.Meta?[CancelQuestions.MetaKey]?.ToJsonString());

    private async Task<McpClient> CreateClientAsync(
        Func<ElicitRequestParams, ValueTask<ElicitResult>>? handler, ElicitationCapability? elicitation = null,
        DelegatingHandler? wire = null)
    {
        var options = new McpClientOptions();
        if (elicitation is not null)
        {
            options.Capabilities = new ClientCapabilities { Elicitation = elicitation };
        }

        if (handler is not null)
        {
            options.Handlers = new McpClientHandlers { ElicitationHandler = (request, _) => handler(request!) };
        }

        var client = await _factory.CreateClientAsync(options, handler: wire);
        _clients.Add(client);
        return client;
    }

    private static async Task<(string Text, bool IsError)> CancelAsync(McpClient client, int orderId)
    {
        var response = await client.CallToolAsync(
            "cancel_order",
            new Dictionary<string, object?> { ["order_id"] = orderId, ["reason"] = "customer asked" },
            cancellationToken: TestContext.Current.CancellationToken);

        return (response.Content.OfType<TextContentBlock>().Single().Text, response.IsError == true);
    }
}
