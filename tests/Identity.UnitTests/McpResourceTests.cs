using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using eShop.Identity.API.Configuration;
using eShop.Identity.API.Models;
using eShop.Identity.API.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace eShop.Identity.UnitTests;

/// <summary>
/// The MCP server URL as an RFC 8707 resource, checked against Duende itself: the real validators and the
/// real Config, in memory, on a free loopback port.
/// </summary>
[TestClass]
public class McpResourceTests
{
    private const string McpUrl = "http://localhost:5230/mcp";
    private const string Issuer = "https://identity.test";
    private const string AudienceProbeClient = "audience-probe";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task Authorize_WithTheMcpUrlAsResource_GoesToLogin()
    {
        await using var app = await StartAsync();

        var location = await AuthorizeAsync(app, McpUrl);

        Assert.Contains("/Account/Login", location);
    }

    [TestMethod]
    public async Task Authorize_WithAnotherResource_IsRefused()
    {
        await using var app = await StartAsync();

        var location = await AuthorizeAsync(app, "http://localhost:9999/mcp");

        Assert.DoesNotContain("/Account/Login", location);
    }

    [TestMethod]
    public async Task ExchangedTokens_CarryTheMcpUrlAsAudience()
    {
        await using var app = await StartAsync();
        var tools = app.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityServerTools>();
        var userToken = await tools.IssueJwtAsync(300,
        [
            new Claim("sub", "user-1"),
            new Claim("client_id", "eshop-assistant-ui"),
            new Claim("aud", "assistant"),
            new Claim("scope", "assistant"),
        ]);

        var mcpToken = await ExchangeAsync(app, "eshop-assistant", "assistant-secret", userToken, "eshop-mcp");
        var mcpClaims = Payload(mcpToken);

        Assert.AreEqual(McpUrl, mcpClaims.GetProperty("aud").GetString());
        Assert.AreEqual("eshop-assistant", mcpClaims.GetProperty("client_id").GetString());
        Assert.AreEqual("user-1", mcpClaims.GetProperty("sub").GetString());
        Assert.AreEqual("support", mcpClaims.GetProperty("role").GetString());

        // The second hop accepts a subject token with that audience and gives an orders token.
        var ordersToken = await ExchangeAsync(app, "eshop-mcp", "mcp-secret", mcpToken, "orders");

        Assert.AreEqual("orders", Payload(ordersToken).GetProperty("aud").GetString());
    }

    // The eShop host sends "resource" (RFC 8707) with the scope on the token exchange, as MCP clients must.
    [TestMethod]
    public async Task Exchange_WithTheMcpUrlAsResource_GivesThatAudience()
    {
        await using var app = await StartAsync();
        var tools = app.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityServerTools>();
        var userToken = await tools.IssueJwtAsync(300,
        [
            new Claim("sub", "user-1"),
            new Claim("client_id", "eshop-assistant-ui"),
            new Claim("aud", "assistant"),
            new Claim("scope", "assistant"),
        ]);

        var mcpToken = await ExchangeAsync(app, "eshop-assistant", "assistant-secret", userToken, "eshop-mcp", McpUrl);

        Assert.AreEqual(McpUrl, Payload(mcpToken).GetProperty("aud").GetString());
    }

    // Basket.API and Webhooks.API validate the audience, so a token for their scope must name them.
    [TestMethod]
    [DataRow("basket")]
    [DataRow("webhooks")]
    [DataRow("orders")]
    public async Task ScopeTokens_CarryTheServiceAsAudience(string scope)
    {
        await using var app = await StartAsync();
        using var http = new HttpClient();
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = AudienceProbeClient,
            ["client_secret"] = "probe-secret",
            ["scope"] = scope,
        });

        using var response = await http.PostAsync(app.Urls.First() + "/connect/token", content, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);
        var token = JsonDocument.Parse(body).RootElement.GetProperty("access_token").GetString()!;
        Assert.IsTrue(Payload(token).TryGetProperty("aud", out var audience), "The token has no aud claim.");
        Assert.AreEqual(scope, audience.GetString());
    }

    private async Task<string> AuthorizeAsync(WebApplication app, string resource)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var query = new Dictionary<string, string>
        {
            ["client_id"] = "claude-code",
            ["response_type"] = "code",
            ["redirect_uri"] = "http://localhost:8765/callback",
            ["scope"] = "eshop-mcp offline_access",
            ["code_challenge"] = new string('a', 43),
            ["code_challenge_method"] = "S256",
            ["resource"] = resource,
        };
        var url = app.Urls.First() + "/connect/authorize?"
            + string.Join("&", query.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));

        using var response = await http.GetAsync(url, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.ToString();
    }

    private async Task<string> ExchangeAsync(WebApplication app, string clientId, string secret, string subjectToken, string scope,
        string resource = null)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = Config.TokenExchangeGrantType,
            ["subject_token"] = subjectToken,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["scope"] = scope,
        };
        if (resource is not null)
        {
            form["resource"] = resource;
        }

        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, app.Urls.First() + "/connect/token")
        {
            Content = new FormUrlEncodedContent(form),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));

        using var response = await http.SendAsync(request, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("access_token").GetString()!;
    }

    private static JsonElement Payload(string jwt)
    {
        var part = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        part = part.PadRight(part.Length + (4 - part.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(part)).RootElement.Clone();
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["McpResourceUrl"] = McpUrl,
            ["ClaudeCodeClient"] = "true",
            ["McpClientSecret"] = "mcp-secret",
            ["AssistantClientSecret"] = "assistant-secret",
            ["AssistantUiClient"] = "https://ui.example",
        });

        var user = new ApplicationUser { Id = "user-1", UserName = "u" };
        var userManager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.FindByIdAsync("user-1").Returns(user);
        userManager.GetRolesAsync(user).Returns(["support"]);
        builder.Services.AddSingleton(userManager);

        builder.Services.AddIdentityServer(options =>
            {
                options.IssuerUri = Issuer;
                options.KeyManagement.Enabled = false;
            })
            .AddInMemoryIdentityResources(Config.GetResources())
            .AddInMemoryApiScopes(Config.GetApiScopes(builder.Configuration))
            .AddInMemoryApiResources(Config.GetApis(builder.Configuration))
            .AddInMemoryClients(Config.GetClients(builder.Configuration).Append(new Client
            {
                ClientId = AudienceProbeClient,
                AllowedGrantTypes = GrantTypes.ClientCredentials,
                ClientSecrets = { new Secret("probe-secret".Sha256()) },
                AllowedScopes = { "orders", "basket", "webhooks" },
            }))
            .AddExtensionGrantValidator<TokenExchangeGrantValidator>()
            .AddProfileService<ProfileService>()
            .AddDeveloperSigningCredential(persistKey: false);

        var app = builder.Build();
        app.UseIdentityServer();
        await app.StartAsync(TestContext.CancellationToken);
        return app;
    }
}
