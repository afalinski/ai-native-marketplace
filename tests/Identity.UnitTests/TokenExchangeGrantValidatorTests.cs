using System.Collections.Specialized;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;
using eShop.Identity.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace eShop.Identity.UnitTests;

[TestClass]
public class TokenExchangeGrantValidatorTests
{
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    private const string McpUrl = "http://localhost:5230/mcp";

    private readonly ITokenValidator _tokenValidator = Substitute.For<ITokenValidator>();

    [TestMethod]
    public async Task ValidExchange_ReturnsSubjectAndAct()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp");

        Assert.IsFalse(context.Result.IsError, context.Result.Error);
        await _tokenValidator.Received(1).ValidateAccessTokenAsync("the-subject-token", Arg.Any<string>());
        Assert.AreEqual("42", context.Result.Subject.FindFirst(JwtClaimTypes.Subject)?.Value);
        var claim = ActClaim(context);
        Assert.AreEqual(IdentityServerConstants.ClaimValueTypes.Json, claim.ValueType);
        var json = JsonNode.Parse(claim.Value)!.AsObject();
        Assert.AreEqual("eshop-assistant", (string)json["client_id"]);
        Assert.IsFalse(json.ContainsKey("act"));
        Assert.AreEqual("urn:ietf:params:oauth:grant-type:token-exchange", context.Result.Subject.FindFirst(JwtClaimTypes.AuthenticationMethod)?.Value);
    }

    [TestMethod]
    public async Task NestedAct_WhenSubjectAlreadyDelegated()
    {
        var previous = new Claim("act", "{\"client_id\":\"eshop-assistant\"}", IdentityServerConstants.ClaimValueTypes.Json);
        var context = await ExchangeAsync("eshop-mcp", [McpUrl], "orders", extraClaims: [previous]);

        Assert.IsFalse(context.Result.IsError, context.Result.Error);
        var json = JsonNode.Parse(ActClaim(context).Value)!.AsObject();
        Assert.AreEqual("eshop-mcp", (string)json["client_id"]);
        Assert.AreEqual("eshop-assistant", (string)json["act"]!["client_id"]);
    }

    [TestMethod]
    public async Task MalformedPreviousAct_InvalidGrant()
    {
        var bad = new Claim("act", "not json", IdentityServerConstants.ClaimValueTypes.Json);
        var context = await ExchangeAsync("eshop-mcp", [McpUrl], "orders", extraClaims: [bad]);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    [DataRow("[]")]
    [DataRow("\"text\"")]
    [DataRow("42")]
    [DataRow("null")]
    public async Task NonObjectPreviousAct_InvalidGrant(string value)
    {
        var bad = new Claim("act", value, IdentityServerConstants.ClaimValueTypes.Json);
        var context = await ExchangeAsync("eshop-mcp", [McpUrl], "orders", extraClaims: [bad]);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task MultipleActClaims_InvalidGrant()
    {
        Claim[] acts =
        [
            new Claim("act", "{\"client_id\":\"eshop-assistant\"}", IdentityServerConstants.ClaimValueTypes.Json),
            new Claim("act", "{\"client_id\":\"other\"}", IdentityServerConstants.ClaimValueTypes.Json),
        ];
        var context = await ExchangeAsync("eshop-mcp", [McpUrl], "orders", extraClaims: acts);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task MissingSubjectToken_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp", token: null);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task WrongTokenType_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp",
            tokenType: "urn:ietf:params:oauth:token-type:jwt");

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task InvalidToken_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp", validToken: false);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task TokenWithoutSubject_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp", subject: null);

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task UnknownClient_InvalidGrant()
    {
        var context = await ExchangeAsync("someone-else", ["assistant"], "eshop-mcp");

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task WrongSourceAudience_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-mcp", ["assistant"], "orders");

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task MultipleAudiences_AnyMatchIsEnough()
    {
        var context = await ExchangeAsync("eshop-assistant", ["orders", "assistant"], "eshop-mcp");

        Assert.IsFalse(context.Result.IsError, context.Result.Error);
    }

    [TestMethod]
    public async Task WrongTargetScope_InvalidScope()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "orders");

        AssertError(context, "invalid_scope");
    }

    [TestMethod]
    public async Task ExtraScope_InvalidScope()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], "eshop-mcp orders");

        AssertError(context, "invalid_scope");
    }

    [TestMethod]
    public async Task NoScope_InvalidScope()
    {
        var context = await ExchangeAsync("eshop-assistant", ["assistant"], scope: null);

        AssertError(context, "invalid_scope");
    }

    [TestMethod]
    public async Task OldLogicalAudience_IsNoLongerAccepted()
    {
        var context = await ExchangeAsync("eshop-mcp", ["eshop-mcp"], "orders");

        AssertError(context, "invalid_grant");
    }

    [TestMethod]
    public async Task McpClient_WithoutConfiguredUrl_InvalidGrant()
    {
        var context = await ExchangeAsync("eshop-mcp", [McpUrl], "orders", mcpUrl: null);

        AssertError(context, "invalid_grant");
    }

    private static void AssertError(ExtensionGrantValidationContext context, string error)
    {
        Assert.IsTrue(context.Result.IsError);
        Assert.AreEqual(error, context.Result.Error);
    }

    private static Claim ActClaim(ExtensionGrantValidationContext context) =>
        context.Result.Subject.Claims.Single(c => c.Type == "act");

    private async Task<ExtensionGrantValidationContext> ExchangeAsync(
        string clientId,
        string[] audiences,
        string scope,
        string token = "the-subject-token",
        string tokenType = AccessTokenType,
        bool validToken = true,
        string subject = "42",
        Claim[] extraClaims = null,
        string mcpUrl = McpUrl)
    {
        var claims = audiences.Select(a => new Claim(JwtClaimTypes.Audience, a)).ToList();
        if (subject != null)
        {
            claims.Add(new Claim(JwtClaimTypes.Subject, subject));
        }
        claims.AddRange(extraClaims ?? []);

        _tokenValidator.ValidateAccessTokenAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(new TokenValidationResult
            {
                IsError = !validToken,
                Error = validToken ? null : "invalid_token",
                Claims = validToken ? claims : null,
            });

        var raw = new NameValueCollection();
        if (token != null) raw["subject_token"] = token;
        raw["subject_token_type"] = tokenType;
        if (scope != null) raw["scope"] = scope;

        var context = new ExtensionGrantValidationContext
        {
            Request = new ValidatedTokenRequest
            {
                Raw = raw,
                Client = new Client { ClientId = clientId },
                RequestedScopes = scope?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [],
            },
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string> { ["McpResourceUrl"] = mcpUrl })
            .Build();
        var validator = new TokenExchangeGrantValidator(_tokenValidator, configuration, NullLogger<TokenExchangeGrantValidator>.Instance);
        await validator.ValidateAsync(context);
        return context;
    }
}
