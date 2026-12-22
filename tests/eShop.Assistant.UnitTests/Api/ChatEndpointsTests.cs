using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using eShop.Assistant.Tools;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Api;

[TestClass]
public class ChatEndpointsTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var sub))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new("sub", sub.ToString()), new("role", "support") };
            var ticket = new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")), "Test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class FakeTools : IToolSource
    {
        public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AIFunction>>(
                [AIFunctionFactory.Create(() => "[]", "find_stuck_orders")]);
    }

    private static WebApplicationFactory<Program> CreateFactory(string environment = "Development") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("Identity:Url", "http://identity.test");
            b.ConfigureTestServices(services =>
            {
                services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", null);
                services.AddSingleton<IToolSource, FakeTools>();
            });
        });

    private static HttpRequestMessage Post(string message, bool authenticated = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
        {
            Content = JsonContent.Create(new { message }),
        };
        if (authenticated)
        {
            request.Headers.Add("X-Test-User", "u1");
        }

        return request;
    }

    [TestMethod]
    public async Task PostChat_StreamsEventsInOrder()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post("show the stuck orders"), TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.IsTrue(response.Headers.Contains("X-Conversation-Id"));
        var events = body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(b => b.Split('\n')[0]["event: ".Length..])
            .ToList();
        Assert.AreEqual("tool_call", events[0]);
        Assert.AreEqual("done", events[^1]);
        Assert.Contains("\"name\":\"find_stuck_orders\"", body);
    }

    [TestMethod]
    public async Task PostChat_Unauthenticated_401()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post("hi", authenticated: false), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task PostChat_BadConversationId_400()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = Post("hi");
        request.Content = JsonContent.Create(new { conversationId = "bad id!", message = "hi" });

        using var response = await client.SendAsync(request, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task TooLongMessage_400()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post(new string('a', 4001)), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        // Refused before the stream: no conversation was opened.
        Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.IsFalse(response.Headers.Contains("X-Conversation-Id"));
        Assert.Contains("4000", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task MessageAtTheLimit_IsAccepted()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post(new string('a', 4000)), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task Info_ReportsScriptedModeAndRole()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/info");
        request.Headers.Add("X-Test-User", "u1");

        using var response = await client.SendAsync(request, TestContext.CancellationToken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("scripted", json.RootElement.GetProperty("mode").GetString());
        Assert.AreEqual("claude-sonnet-5-5", json.RootElement.GetProperty("model").GetString());
        Assert.AreEqual("support", json.RootElement.GetProperty("role").GetString());
        var tools = json.RootElement.GetProperty("tools").EnumerateArray().Select(e => e.GetString()).ToList();
        CollectionAssert.Contains(tools, "cancel_order");
        Assert.AreEqual(4000, json.RootElement.GetProperty("maxMessageChars").GetInt32());
    }

    [TestMethod]
    public void Startup_OutsideDevelopmentWithoutKey_Fails()
    {
        using var factory = CreateFactory("Production");

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("AnthropicApiKey", ex.ToString());
    }
}
