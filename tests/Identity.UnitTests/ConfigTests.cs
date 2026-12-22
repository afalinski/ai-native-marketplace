using Duende.IdentityServer.Models;
using eShop.Identity.API.Configuration;
using Microsoft.Extensions.Configuration;

namespace eShop.Identity.UnitTests;

[TestClass]
public class ConfigTests
{
    private static readonly string ExchangeGrant = "urn:ietf:params:oauth:grant-type:token-exchange";

    private static IConfiguration Build(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value))
            .Build();

    private const string McpUrl = "http://localhost:5230/mcp";

    private static IConfiguration Full() => Build(
        ("McpResourceUrl", McpUrl),
        ("McpClientSecret", "mcp-secret"),
        ("AssistantClientSecret", "assistant-secret"),
        ("AssistantUiClient", "https://ui.example"));

    [TestMethod]
    public void ApiResources_HaveScopesAndRoleClaim()
    {
        var apis = Config.GetApis(Full()).ToDictionary(a => a.Name);
        var scopes = Config.GetApiScopes(Full()).Select(s => s.Name).ToList();

        foreach (var (name, scope) in new[] { ("assistant", "assistant"), (McpUrl, "eshop-mcp"), ("orders", "orders") })
        {
            CollectionAssert.Contains(apis[name].Scopes.ToList(), scope);
            CollectionAssert.Contains(apis[name].UserClaims.ToList(), "role");
            CollectionAssert.Contains(scopes, scope);
        }
    }

    [TestMethod]
    public void AssistantUiClient_IsPublicPkceWithExactUris()
    {
        var client = Config.GetClients(Full()).Single(c => c.ClientId == "eshop-assistant-ui");

        Assert.IsFalse(client.RequireClientSecret);
        Assert.IsTrue(client.RequirePkce);
        Assert.IsEmpty(client.ClientSecrets);
        CollectionAssert.AreEquivalent(new[] { "authorization_code" }, client.AllowedGrantTypes.ToList());
        CollectionAssert.AreEquivalent(new[] { "https://ui.example/auth/callback" }, client.RedirectUris.ToList());
        CollectionAssert.AreEquivalent(new[] { "https://ui.example/" }, client.PostLogoutRedirectUris.ToList());
        CollectionAssert.AreEquivalent(new[] { "https://ui.example" }, client.AllowedCorsOrigins.ToList());
        CollectionAssert.AreEquivalent(new[] { "openid", "profile", "assistant" }, client.AllowedScopes.ToList());
        // Only implicit and hybrid flows use it.
        Assert.IsFalse(client.AllowAccessTokensViaBrowser);
        // The SPA has no silent renew.
        Assert.AreEqual(7200, client.AccessTokenLifetime);
    }

    [TestMethod]
    public void AssistantClient_ExchangeOnlyToMcpScope()
    {
        var client = Config.GetClients(Full()).Single(c => c.ClientId == "eshop-assistant");

        CollectionAssert.AreEquivalent(new[] { ExchangeGrant }, client.AllowedGrantTypes.ToList());
        Assert.AreEqual(Config.TokenExchangeGrantType, ExchangeGrant);
        CollectionAssert.AreEquivalent(new[] { "eshop-mcp" }, client.AllowedScopes.ToList());
        Assert.AreEqual(300, client.AccessTokenLifetime);
        Assert.HasCount(1, client.ClientSecrets);
    }

    [TestMethod]
    public void McpClient_ExchangeOnlyToOrdersScope()
    {
        var client = Config.GetClients(Full()).Single(c => c.ClientId == "eshop-mcp");

        CollectionAssert.AreEquivalent(new[] { ExchangeGrant }, client.AllowedGrantTypes.ToList());
        CollectionAssert.AreEquivalent(new[] { "orders" }, client.AllowedScopes.ToList());
        Assert.AreEqual(300, client.AccessTokenLifetime);
    }

    [TestMethod]
    public void ClaudeCodeClient_IsPublicPkceWithExactRedirect()
    {
        var client = Config.GetClients(Build(("ClaudeCodeClient", "true"))).Single(c => c.ClientId == "claude-code");

        Assert.IsFalse(client.RequireClientSecret);
        Assert.IsEmpty(client.ClientSecrets);
        Assert.IsTrue(client.RequirePkce);
        Assert.IsFalse(client.AllowPlainTextPkce);
        // A local page could start a flow, so the user has to see it every time.
        Assert.IsTrue(client.RequireConsent);
        Assert.IsFalse(client.AllowRememberConsent);
        Assert.IsFalse(client.AllowAccessTokensViaBrowser);
        Assert.AreEqual(28800, client.AbsoluteRefreshTokenLifetime);
        CollectionAssert.AreEquivalent(new[] { "authorization_code" }, client.AllowedGrantTypes.ToList());
        CollectionAssert.AreEquivalent(new[] { "http://localhost:8765/callback" }, client.RedirectUris.ToList());
        CollectionAssert.AreEquivalent(new[] { "openid", "profile", "eshop-mcp" }, client.AllowedScopes.ToList());
        Assert.IsTrue(client.AllowOfflineAccess);
        Assert.AreEqual(TokenUsage.OneTimeOnly, client.RefreshTokenUsage);
        Assert.AreEqual(600, client.AccessTokenLifetime);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("false")]
    public void ClaudeCodeClient_WithoutFlag_NotRegistered(string flag)
    {
        var configuration = flag is null ? Full() : Build(("ClaudeCodeClient", flag));

        CollectionAssert.DoesNotContain(Config.GetClients(configuration).Select(c => c.ClientId).ToList(), "claude-code");
    }

    // The access token takes "aud" and the user claims from the API resources of the granted scope.
    [TestMethod]
    public void McpResource_IsNamedByTheServerUrl_AndCarriesTheScope()
    {
        var api = Config.GetApis(Full()).Single(a => a.Scopes.Contains("eshop-mcp"));

        Assert.AreEqual(McpUrl, api.Name);
        CollectionAssert.AreEquivalent(new[] { "eshop-mcp" }, api.Scopes.ToList());
        CollectionAssert.Contains(api.UserClaims.ToList(), "role");
    }

    // A mistyped URL stops the start; it must not become the name of a resource.
    [TestMethod]
    [DataRow("eshop-mcp")]
    [DataRow("/mcp")]
    [DataRow("localhost:5230/mcp")]
    [DataRow("ftp://localhost/mcp")]
    public void McpResource_UrlThatIsNotAbsoluteHttp_Throws(string url)
    {
        var configuration = Build(("McpResourceUrl", url));

        var ex = Assert.ThrowsExactly<InvalidOperationException>(() => Config.GetApis(configuration).ToList());

        Assert.Contains("McpResourceUrl", ex.Message);
    }

    // A resource with a logical name would give tokens that are not bound to the server, so there is none.
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public void McpResource_WithoutUrl_NotRegistered(string url)
    {
        var configuration = url is null ? Build() : Build(("McpResourceUrl", url));

        CollectionAssert.DoesNotContain(Config.GetApiScopes(configuration).Select(s => s.Name).ToList(), "eshop-mcp");
        Assert.IsFalse(Config.GetApis(configuration).Any(a => a.Scopes.Contains("eshop-mcp")));
        CollectionAssert.AreEquivalent(
            new[] { "assistant", "basket", "orders", "webhooks" }, Config.GetApis(configuration).Select(a => a.Name).ToList());
    }

    [TestMethod]
    public void MissingSecret_ClientNotRegistered()
    {
        var ids = Config.GetClients(Build()).Select(c => c.ClientId).ToList();

        CollectionAssert.DoesNotContain(ids, "eshop-mcp");
        CollectionAssert.DoesNotContain(ids, "eshop-assistant");
        CollectionAssert.DoesNotContain(ids, "eshop-assistant-ui");
    }
}
