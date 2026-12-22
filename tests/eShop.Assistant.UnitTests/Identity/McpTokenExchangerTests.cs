#nullable enable

using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using eShop.Assistant.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Identity;

[TestClass]
public class McpTokenExchangerTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class CapturingHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static IConfiguration Config(string? secret = "s3cret", string? resourceUrl = "http://mcp/mcp", string? mcpUrl = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Url"] = "http://identity/",
            ["Identity:ClientSecret"] = secret,
            ["Mcp:ResourceUrl"] = resourceUrl,
            ["Mcp:Url"] = mcpUrl,
        }).Build();

    [TestMethod]
    public async Task Exchanger_SendsAssistantClientAndMcpScope()
    {
        using var handler = new CapturingHandler(HttpStatusCode.OK, """{"access_token":"mcp-token","expires_in":300,"token_type":"Bearer"}""");
        using var http = new HttpClient(handler);
        var time = new FakeTimeProvider();
        var exchanger = new McpTokenExchanger(http, Config(), time);

        var (token, expiresAt) = await exchanger.ExchangeAsync("user-token", TestContext.CancellationToken);

        Assert.AreEqual("mcp-token", token);
        Assert.AreEqual(time.GetUtcNow().AddSeconds(300), expiresAt);
        Assert.AreEqual("http://identity/connect/token", handler.Request!.RequestUri!.ToString());
        var form = handler.Body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.AreEqual("urn:ietf:params:oauth:grant-type:token-exchange", form["grant_type"]);
        Assert.AreEqual("user-token", form["subject_token"]);
        Assert.AreEqual("urn:ietf:params:oauth:token-type:access_token", form["subject_token_type"]);
        Assert.AreEqual("eshop-mcp", form["scope"]);
        Assert.AreEqual("http://mcp/mcp", form["resource"]);
        Assert.AreEqual("Basic", handler.Request.Headers.Authorization!.Scheme);
        var basic = Encoding.UTF8.GetString(Convert.FromBase64String(handler.Request.Headers.Authorization.Parameter!));
        Assert.AreEqual("eshop-assistant:s3cret", basic);
    }

    // Without Mcp:ResourceUrl the resource is the URL that the host calls.
    [TestMethod]
    public async Task Exchanger_WithoutResourceUrl_NamesTheMcpEndpoint()
    {
        using var handler = new CapturingHandler(HttpStatusCode.OK, """{"access_token":"mcp-token","expires_in":300,"token_type":"Bearer"}""");
        using var http = new HttpClient(handler);
        var exchanger = new McpTokenExchanger(http, Config(resourceUrl: null, mcpUrl: "http://other/"), TimeProvider.System);

        await exchanger.ExchangeAsync("user-token", TestContext.CancellationToken);

        Assert.Contains("resource=" + Uri.EscapeDataString("http://other/mcp"), handler.Body);
    }

    [TestMethod]
    public async Task Exchanger_Failure_ThrowsWithoutTokenValues()
    {
        using var handler = new CapturingHandler(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        using var http = new HttpClient(handler);
        var exchanger = new McpTokenExchanger(http, Config(), TimeProvider.System);

        var ex = await Assert.ThrowsAsync<McpTokenExchangeException>(
            () => exchanger.ExchangeAsync("user-token", TestContext.CancellationToken));

        Assert.Contains("invalid_grant", ex.Message);
        Assert.DoesNotContain("user-token", ex.Message);
        Assert.DoesNotContain("s3cret", ex.Message);
    }

    [TestMethod]
    public async Task Exchanger_WithoutSecret_Throws()
    {
        using var handler = new CapturingHandler(HttpStatusCode.OK, "{}");
        using var http = new HttpClient(handler);
        var exchanger = new McpTokenExchanger(http, Config(null), TimeProvider.System);

        await Assert.ThrowsAsync<McpTokenExchangeException>(
            () => exchanger.ExchangeAsync("user-token", TestContext.CancellationToken));
    }
}
