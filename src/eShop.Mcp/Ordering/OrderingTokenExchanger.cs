using IdentityModel;
using IdentityModel.Client;

using Microsoft.Extensions.Http.Resilience;

using Polly.CircuitBreaker;
using Polly.Timeout;

namespace eShop.Mcp.Ordering;

// Trades the caller's access token for a short-lived token for Ordering.API (RFC 8693 token exchange).
// Nothing is cached: an exchanged token belongs to one user and one call. Token values are never logged.
public sealed class OrderingTokenExchanger
{
    private readonly HttpClient _http;
    private readonly IConfiguration _configuration;

    public OrderingTokenExchanger(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _configuration = configuration;
    }

    public async Task<string> ExchangeAsync(string subjectToken, CancellationToken ct)
    {
        var authority = _configuration["Identity:Url"];
        var secret = _configuration["Identity:ClientSecret"];
        if (string.IsNullOrEmpty(authority) || string.IsNullOrEmpty(secret))
        {
            throw new OrderingApiException("Identity:Url or Identity:ClientSecret is not configured.");
        }

        TokenResponse response;
        try
        {
            // The client authenticates with HTTP Basic (the IdentityModel default).
            response = await _http.RequestTokenExchangeTokenAsync(
                new TokenExchangeTokenRequest
                {
                    Address = authority.TrimEnd('/') + "/connect/token",
                    ClientId = "eshop-mcp",
                    ClientSecret = secret,
                    SubjectToken = subjectToken,
                    SubjectTokenType = OidcConstants.TokenTypeIdentifiers.AccessToken,
                    Scope = "orders"
                },
                ct);
        }
        catch (HttpRequestException ex)
        {
            throw new OrderingApiException("Identity.API is not reachable.", null, ex);
        }
        catch (Exception ex) when (ex is TimeoutRejectedException or BrokenCircuitException)
        {
            // Nothing was sent to Ordering yet, so the order is unchanged.
            throw new OrderingApiException("Identity.API did not answer in time.", null, ex);
        }

        if (response.IsError || string.IsNullOrEmpty(response.AccessToken))
        {
            throw new OrderingApiException(
                $"Token exchange failed: {response.Error ?? response.ErrorDescription ?? "no token returned"}",
                (int?)response.HttpStatusCode,
                response.Exception);
        }

        return response.AccessToken;
    }
}

public static class OrderingTokenExchangerRegistration
{
    public static IServiceCollection AddOrderingTokenExchanger(this IServiceCollection services)
    {
        // Same as the Ordering client: keep timeout and circuit breaker, but never retry the exchange.
#pragma warning disable EXTEXP0001
        services
            .AddHttpClient<OrderingTokenExchanger>()
            .RemoveAllResilienceHandlers()
            .AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
#pragma warning restore EXTEXP0001
        return services;
    }
}
