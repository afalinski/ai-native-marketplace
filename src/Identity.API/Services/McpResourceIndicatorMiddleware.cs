using Microsoft.Extensions.Primitives;

namespace eShop.Identity.API.Services;

/// <summary>
/// MCP clients must send the RFC 8707 "resource" parameter with the MCP server URL. No resource has that name here:
/// the audience of an MCP token comes from the eshop-mcp scope, and Duende answers "invalid_target".
/// This removes the parameter, but only for the Claude Code client and only for our own MCP server URL.
/// </summary>
public class McpResourceIndicatorMiddleware(RequestDelegate next, string mcpResourceUrl)
{
    private const string Resource = "resource";
    private const string ClientId = "client_id";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;

        if (request.Path.Equals("/connect/authorize", StringComparison.OrdinalIgnoreCase)
            && IsOurs(request.Query[ClientId], request.Query[Resource]))
        {
            request.QueryString = QueryString.Create(request.Query.Where(p => p.Key != Resource));
        }
        else if (request.Path.Equals("/connect/token", StringComparison.OrdinalIgnoreCase) && request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(context.RequestAborted);
            if (IsOurs(form[ClientId], form[Resource]))
            {
                request.Form = new FormCollection(form.Where(p => p.Key != Resource).ToDictionary(p => p.Key, p => p.Value));
            }
        }

        await next(context);
    }

    private bool IsOurs(StringValues clientId, StringValues resource) =>
        clientId == Config.ClaudeCodeClientId && resource == mcpResourceUrl;
}
