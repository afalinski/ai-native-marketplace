using IdentityModel;
using IdentityModel.Client;

namespace eShop.Assistant.Identity;

/// <summary>
/// Trades the user's access token for a short-lived token for eShop.Mcp (RFC 8693 token exchange).
/// Token values are never logged and never put into an exception message.
/// </summary>
public class McpTokenExchanger(HttpClient http, IConfiguration configuration, TimeProvider time)
{
    public virtual async Task<(string Token, DateTimeOffset ExpiresAt)> ExchangeAsync(
        string subjectToken, CancellationToken ct)
    {
        var authority = configuration["Identity:Url"];
        var secret = configuration["Identity:ClientSecret"];
        if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrEmpty(secret))
        {
            throw new McpTokenExchangeException("Identity:Url or Identity:ClientSecret is not configured.");
        }

        TokenResponse response;
        try
        {
            // The client authenticates with HTTP Basic (the IdentityModel default).
            response = await http.RequestTokenExchangeTokenAsync(
                new TokenExchangeTokenRequest
                {
                    Address = authority.TrimEnd('/') + "/connect/token",
                    ClientId = "eshop-assistant",
                    ClientSecret = secret,
                    SubjectToken = subjectToken,
                    SubjectTokenType = OidcConstants.TokenTypeIdentifiers.AccessToken,
                    Scope = "eshop-mcp",
                    // The MCP authorization spec: a token request names the server the token is for (RFC 8707).
                    Resource = McpServerUrl.Resource(configuration),
                },
                ct);
        }
        catch (HttpRequestException ex)
        {
            throw new McpTokenExchangeException("Identity.API is not reachable.", ex);
        }

        if (response.IsError || string.IsNullOrEmpty(response.AccessToken))
        {
            throw new McpTokenExchangeException(
                $"Token exchange failed: {response.Error ?? response.ErrorDescription ?? "no token returned"}",
                response.Exception);
        }

        return (response.AccessToken, time.GetUtcNow().AddSeconds(response.ExpiresIn));
    }
}
