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
            request.QueryString = QueryString.Create(request.Query.Where(p => !IsResource(p.Key)));
        }
        else if (request.Path.Equals("/connect/token", StringComparison.OrdinalIgnoreCase) && request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(context.RequestAborted);
            if (IsOurs(form[ClientId], form[Resource]))
            {
                request.Form = new FormCollection(form
                    .Where(p => !IsResource(p.Key))
                    .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase));
            }
        }

        await next(context);
    }

    // Parameter names are looked up without case, so they are removed without case too.
    private static bool IsResource(string key) => string.Equals(key, Resource, StringComparison.OrdinalIgnoreCase);

    private bool IsOurs(StringValues clientId, StringValues resource) =>
        clientId == Config.ClaudeCodeClientId && resource == mcpResourceUrl;
}
