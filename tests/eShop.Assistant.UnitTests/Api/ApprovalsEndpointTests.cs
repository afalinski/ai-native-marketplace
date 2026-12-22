#nullable enable

using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using eShop.Assistant.Llm;
using eShop.Assistant.Tools;
using eShop.Assistant.UnitTests.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace eShop.Assistant.UnitTests.Api;

[TestClass]
public class ApprovalsEndpointTests
{
    public TestContext TestContext { get; set; } = null!;

    private const string UiOrigin = "http://ui.test";

    private sealed class FakeTools : IToolSource
    {
        private int _cancels;

        public int Cancels => _cancels;

        public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AIFunction>>(
            [
                AIFunctionFactory.Create(() => "[9002]", "find_stuck_orders"),
                AIFunctionFactory.Create((int order_id, string reason) =>
                {
                    Interlocked.Increment(ref _cancels);
                    return $"order {order_id} cancelled";
                }, "cancel_order"),
            ]);
    }

    private sealed class ThrowingTools : IToolSource
    {
        public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
            throw new HttpRequestException("secret-token at http://identity.internal/connect/token");
    }

    private sealed class ListLogs : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<Exception> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception is not null)
            {
                Errors.Enqueue(exception);
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Never answers; ends only when the call is cancelled.</summary>
    private sealed class HangingChatClient : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new ChatResponse();
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        Action<IServiceCollection>? services = null, string? uiOrigin = null) =>
        TestSigning.RealJwtFactory().WithWebHostBuilder(b =>
        {
            // A broken approval path must fail the test fast, not after the default 300 seconds.
            b.UseSetting("Assistant:ApprovalTimeoutSeconds", "20");
            if (uiOrigin is not null)
            {
                b.UseSetting("AssistantUi:Origin", uiOrigin);
            }

            b.ConfigureTestServices(s => services?.Invoke(s));
        });

    private static HttpRequestMessage Request(HttpMethod method, string url, string sub, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestSigning.Token("assistant", sub));
        return request;
    }

    private static HttpRequestMessage Chat(string message, string sub = "u1") =>
        Request(HttpMethod.Post, "/api/chat", sub, JsonContent.Create(new { message }));

    private static HttpRequestMessage Approval(string id, string sub, bool approve = true) =>
        Request(HttpMethod.Post, $"/api/approvals/{id}", sub, JsonContent.Create(new { approve }));

    // Reads the stream up to the confirmation card; the turn is then waiting for the answer.
    private async Task<string> ReadApprovalId(StreamReader reader)
    {
        while (await reader.ReadLineAsync(TestContext.CancellationToken) is { } line)
        {
            if (line == "event: confirm_required")
            {
                var data = await reader.ReadLineAsync(TestContext.CancellationToken);
                using var json = JsonDocument.Parse(data!["data: ".Length..]);
                return json.RootElement.GetProperty("approvalId").GetString()!;
            }
        }

        Assert.Fail("The stream ended without confirm_required.");
        return "";
    }

    [TestMethod]
    public async Task Approve_204_AndLoopContinues()
    {
        var tools = new FakeTools();
        await using var factory = CreateFactory(s => s.AddSingleton<IToolSource>(tools));
        using var client = factory.CreateClient();
        using var chat = Chat("show the stuck orders");
        using var stream = await client.SendAsync(chat, HttpCompletionOption.ResponseHeadersRead, TestContext.CancellationToken);
        using var reader = new StreamReader(await stream.Content.ReadAsStreamAsync(TestContext.CancellationToken));
        var id = await ReadApprovalId(reader);
        Assert.AreEqual(0, tools.Cancels);

        using var approval = Approval(id, "u1");
        using var response = await client.SendAsync(approval, TestContext.CancellationToken);
        var rest = await reader.ReadToEndAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("event: tool_result", rest);
        Assert.Contains("order 9002 cancelled", rest);
        Assert.Contains("event: done", rest);
        Assert.AreEqual(1, tools.Cancels);

        using var again = Approval(id, "u1");
        using var repeated = await client.SendAsync(again, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NotFound, repeated.StatusCode);
    }

    [TestMethod]
    public async Task OtherUsersApproval_404()
    {
        var tools = new FakeTools();
        await using var factory = CreateFactory(s => s.AddSingleton<IToolSource>(tools));
        using var client = factory.CreateClient();
        using var chat = Chat("show the stuck orders");
        using var stream = await client.SendAsync(chat, HttpCompletionOption.ResponseHeadersRead, TestContext.CancellationToken);
        using var reader = new StreamReader(await stream.Content.ReadAsStreamAsync(TestContext.CancellationToken));
        var id = await ReadApprovalId(reader);

        using var foreign = Approval(id, "u2");
        using var foreignResponse = await client.SendAsync(foreign, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        Assert.AreEqual(0, tools.Cancels);

        // Still pending: the owner can answer it.
        using var own = Approval(id, "u1", approve: false);
        using var ownResponse = await client.SendAsync(own, TestContext.CancellationToken);
        var rest = await reader.ReadToEndAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, ownResponse.StatusCode);
        Assert.Contains("\"decision\":\"denied\"", rest);
        Assert.AreEqual(0, tools.Cancels);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{}")]
    [DataRow("null")]
    [DataRow("{\"approve\":\"yes\"}")]
    [DataRow("not json")]
    public async Task InvalidBody_400(string body)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = Request(HttpMethod.Post, $"/api/approvals/{Guid.NewGuid()}", "u1",
            new StringContent(body, Encoding.UTF8, "application/json"));

        using var response = await client.SendAsync(request, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task UnknownApproval_404_AndAnonymous_401()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var unknown = Approval(Guid.NewGuid().ToString(), "u1");
        using var unknownResponse = await client.SendAsync(unknown, TestContext.CancellationToken);
        using var anonymous = await client.PostAsJsonAsync(
            $"/api/approvals/{Guid.NewGuid()}", new { approve = true }, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, unknownResponse.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [TestMethod]
    public async Task EleventhMessageInMinute_429()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 11; i++)
        {
            using var request = Chat("hi");
            using var response = await client.SendAsync(request, TestContext.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        using var limited = Chat("hi");
        using var limitedResponse = await client.SendAsync(limited, TestContext.CancellationToken);
        Assert.AreEqual(TimeSpan.FromSeconds(60), limitedResponse.Headers.RetryAfter?.Delta);

        using var other = Chat("hi", "u2");
        using var otherResponse = await client.SendAsync(other, TestContext.CancellationToken);
        using var info = Request(HttpMethod.Get, "/api/info", "u1");
        using var infoResponse = await client.SendAsync(info, TestContext.CancellationToken);

        CollectionAssert.AreEqual(Enumerable.Repeat(HttpStatusCode.OK, 10).Append(HttpStatusCode.TooManyRequests).ToList(), statuses);
        Assert.AreEqual(HttpStatusCode.OK, otherResponse.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, infoResponse.StatusCode);
    }

    [TestMethod]
    public async Task HungModelCall_EndsTurnWithErrorEvent()
    {
        await using var factory = CreateFactory(s => s.AddSingleton<IChatClient>(
            new TimeoutChatClient(new HangingChatClient(), TimeSpan.FromMilliseconds(200), TimeProvider.System)));
        using var client = factory.CreateClient();
        using var request = Chat("hi");

        using var response = await client.SendAsync(request, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("event: error", body);
        Assert.Contains("event: done", body);
        Assert.DoesNotContain("confirm_required", body);
    }

    [TestMethod]
    public async Task AnthropicClient_IsWrappedInModelCallTimeout()
    {
        await using var factory = CreateFactory().WithWebHostBuilder(b => b.UseSetting("Assistant:AnthropicApiKey", "test-key"));

        var model = factory.Services.GetRequiredService<IChatClient>();

        Assert.IsInstanceOfType<TimeoutChatClient>(model);
        Assert.AreEqual(TimeSpan.FromSeconds(60), ((TimeoutChatClient)model).Timeout);
    }

    [TestMethod]
    public async Task ToolSourceFailure_GenericErrorEvent_AndLogged()
    {
        var logs = new ListLogs();
        await using var factory = CreateFactory(s =>
        {
            s.AddSingleton<IToolSource, ThrowingTools>();
            s.AddSingleton<ILoggerProvider>(logs);
        });
        using var client = factory.CreateClient();
        using var request = Chat("hi");

        using var response = await client.SendAsync(request, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("event: error", body);
        Assert.Contains("event: done", body);
        Assert.DoesNotContain("secret-token", body);
        Assert.DoesNotContain("identity.internal", body);
        Assert.IsTrue(logs.Errors.OfType<HttpRequestException>().Any());
    }

    private async Task<HttpResponseMessage> Preflight(HttpClient client, string origin, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, url);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await client.SendAsync(request, TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task Cors_AllowsUiOrigin()
    {
        await using var factory = CreateFactory(uiOrigin: UiOrigin);
        using var client = factory.CreateClient();

        using var allowed = await Preflight(client, UiOrigin, "/api/chat");
        using var other = await Preflight(client, "http://evil.test", "/api/chat");
        using var chat = Chat("hi");
        chat.Headers.Add("Origin", UiOrigin);
        using var response = await client.SendAsync(chat, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.AreEqual(UiOrigin, allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var headers = string.Join(",", allowed.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Contains("Authorization", headers);
        Assert.Contains("Content-Type", headers);
        Assert.IsFalse(other.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.AreEqual("X-Conversation-Id", response.Headers.GetValues("Access-Control-Expose-Headers").Single());
    }

    [TestMethod]
    [DataRow("*")]
    [DataRow("ui.test")]
    [DataRow("ftp://ui.test")]
    [DataRow("http://*.ui.test")]
    [DataRow("http://ui.test/app")]
    [DataRow("http://user@ui.test")]
    public void Startup_WithInvalidUiOrigin_Fails(string origin)
    {
        using var factory = CreateFactory(uiOrigin: origin);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("AssistantUi:Origin", ex.ToString());
    }

    [TestMethod]
    public async Task Cors_WithoutConfiguredOrigin_AllowsNobody()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await Preflight(client, UiOrigin, "/api/chat");

        Assert.IsFalse(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
