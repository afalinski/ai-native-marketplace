using System.Security.Claims;
using eShop.Assistant.Identity;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace eShop.Assistant.Tools;

/// <summary>
/// Tools from eShop.Mcp. Scoped: the MCP client is created on the first call, lives for the request
/// and is disposed at its end. Every MCP call carries the token exchanged for the current user.
/// </summary>
public sealed class McpToolSource(
    IConfiguration configuration, McpTokenExchanger exchanger, UserTokenAccessor user, TimeProvider time,
    HostElicitationHandler elicitation)
    : IToolSource, IAsyncDisposable
{
    private McpClient? _client;

    public async Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (_client is null)
        {
            var baseUrl = configuration["Mcp:Url"]
                ?? throw new InvalidOperationException("Mcp:Url is not configured.");
            var handler = new McpAccessTokenHandler(exchanger, user, time) { InnerHandler = new HttpClientHandler() };
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions { Endpoint = new Uri(baseUrl.TrimEnd('/') + "/mcp") },
                new HttpClient(handler),
                ownsHttpClient: true);
            _client = await McpClient.CreateAsync(transport, ClientOptions(elicitation), cancellationToken: ct);
        }

        var tools = await _client.ListToolsAsync(cancellationToken: ct);
        return [.. tools];
    }

    // The server refuses destructive tools for a client that does not declare that it can ask the user.
    public static McpClientOptions ClientOptions(HostElicitationHandler elicitation) => new()
    {
        Capabilities = new ClientCapabilities
        {
            Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() },
        },
        Handlers = new McpClientHandlers { ElicitationHandler = elicitation.HandleAsync },
    };

    public ValueTask DisposeAsync() => _client?.DisposeAsync() ?? ValueTask.CompletedTask;
}
