using System.Net.Http.Headers;

namespace eShop.Assistant.Identity;

/// <summary>
/// Adds the exchanged eShop.Mcp token to every request. One instance serves one chat request:
/// the token is cached for that user token until 60 seconds before it expires.
/// </summary>
public sealed class McpAccessTokenHandler(
    McpTokenExchanger exchanger, UserTokenAccessor user, TimeProvider time) : DelegatingHandler
{
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(60);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _userToken;
    private string? _token;
    private DateTimeOffset _expiresAt;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var subject = user.Current
            ?? throw new McpTokenExchangeException("The request has no user token, so no MCP call is made.");

        string token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is null || _userToken != subject || time.GetUtcNow() >= _expiresAt - Margin)
            {
                (_token, _expiresAt) = await exchanger.ExchangeAsync(subject, ct);
                _userToken = subject;
            }

            token = _token;
        }
        finally
        {
            _lock.Release();
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, ct);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lock.Dispose();
        }

        base.Dispose(disposing);
    }
}
