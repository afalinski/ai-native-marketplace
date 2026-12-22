#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol;
using ModelContextProtocol.Client;

namespace eShop.Mcp.FunctionalTests;

[Collection(McpDatabaseCollection.Name)]
public sealed class McpAuthTests : IAsyncLifetime
{
    private readonly McpDatabaseFixture _fixture;
    private McpServerFactory _factory = default!;

    public McpAuthTests(McpDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync()
    {
        await _fixture.SeedAsync();
        _factory = new McpServerFactory(_fixture.ReadOnlyCatalogCs, _fixture.ReadOnlyOrderingCs);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static StringContent InitializeBody() => new(
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
        System.Text.Encoding.UTF8,
        "application/json");

    private async Task<HttpResponseMessage> PostInitializeAsync(string? token)
    {
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = InitializeBody() };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await http.SendAsync(request);
    }

    // Plain HTTP metadata is for local runs only: Development, or an authority on this machine.
    [Theory]
    [InlineData("Development", "http://identity.test", false)]
    [InlineData("Production", "http://localhost:5223", false)]
    [InlineData("Production", "https://identity.test", true)]
    public void RequiresHttpsMetadata_OutsideLocalRuns(string environment, string identityUrl, bool expected)
    {
        using var factory = _factory.WithWebHostBuilder(b => b
            .UseEnvironment(environment)
            .UseSetting("Identity:Url", identityUrl));

        var options = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.Equal(expected, options.RequireHttpsMetadata);
    }

    [Fact]
    public async Task WrongAudience_401()
    {
        var response = await PostInitializeAsync(TestTokens.Create("orders", "u", "support"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A token with the scope name as audience is not bound to this server.
    [Fact]
    public async Task LogicalNameAsAudience_401()
    {
        var response = await PostInitializeAsync(TestTokens.Create("eshop-mcp", "u", "support"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("eshop-mcp")]
    [InlineData("/mcp")]
    [InlineData("ftp://localhost/mcp")]
    public void WithoutResourceUrl_DoesNotStart(string resourceUrl)
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("Mcp:ResourceUrl", resourceUrl));

        var ex = Assert.Throws<InvalidOperationException>(() => factory.Services);

        Assert.Contains("Mcp:ResourceUrl", ex.Message);
    }

    [Fact]
    public async Task MissingResourceUrlKey_DoesNotStart()
    {
        await using var factory = new McpServerFactory(_fixture.ReadOnlyCatalogCs, _fixture.ReadOnlyOrderingCs, resourceUrlConfigured: false);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.Services);

        Assert.Contains("Mcp:ResourceUrl", ex.Message);
    }

    // The metadata names the configured URL, not whatever host the request came in on.
    [Fact]
    public async Task ResourceMetadata_ResourceIsTheConfiguredUrl()
    {
        await using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("Mcp:ResourceUrl", "http://localhost:5230/mcp"));
        using var http = factory.CreateClient();

        var response = await http.GetAsync("/.well-known/oauth-protected-resource/mcp", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("http://localhost:5230/mcp", doc.RootElement.GetProperty("resource").GetString());
    }

    [Fact]
    public async Task NoToken_401_WithResourceMetadataHeader()
    {
        var response = await PostInitializeAsync(null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("resource_metadata", string.Join(" ", response.Headers.WwwAuthenticate.Select(h => h.ToString())));
    }

    [Fact]
    public async Task ResourceMetadata_ListsIdentityAsAuthorizationServer()
    {
        using var http = _factory.CreateClient();
        var response = await http.GetAsync("/.well-known/oauth-protected-resource/mcp", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var servers = doc.RootElement.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(TestTokens.ResourceUrl, doc.RootElement.GetProperty("resource").GetString());
        Assert.Contains("https://identity.test", servers.Select(s => s!.TrimEnd('/')));
    }

    [Fact]
    public async Task Customer_ListsOnlySearchCatalog()
    {
        await using var client = await _factory.CreateClientAsync(role: null);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["search_catalog"], tools.Select(t => t.Name).ToArray());
    }

    [Fact]
    public async Task Customer_FindStuckOrders_Forbidden()
    {
        await using var client = await _factory.CreateClientAsync(role: null);

        var ex = await Assert.ThrowsAsync<McpProtocolException>(
            () => client.CallToolAsync("find_stuck_orders", new Dictionary<string, object?>(), cancellationToken: TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(McpErrorCode.InvalidRequest, ex.ErrorCode);
        Assert.Contains("Access forbidden", ex.Message);
    }

    [Fact]
    public async Task Customer_CancelOrder_Forbidden_OrderingNeverCalled()
    {
        var ordering = new FakeOrderingCommands();
        await using var factory = new McpServerFactory(_fixture.ReadOnlyCatalogCs, _fixture.ReadOnlyOrderingCs, ordering);
        await using var client = await factory.CreateClientAsync(role: null);

        var ex = await Assert.ThrowsAsync<McpProtocolException>(
            () => client.CallToolAsync(
                "cancel_order",
                new Dictionary<string, object?> { ["order_id"] = 9002, ["reason"] = "customer asked" },
                cancellationToken: TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(McpErrorCode.InvalidRequest, ex.ErrorCode);
        Assert.Contains("Access forbidden", ex.Message);
        Assert.Empty(ordering.Calls);
    }

    [Fact]
    public async Task Support_ListsSixTools()
    {
        await using var client = await _factory.CreateClientAsync();

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(6, tools.Count);
    }
}
