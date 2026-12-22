namespace eShop.Assistant.Identity;

/// <summary>
/// The URL of eShop.Mcp. <c>Mcp:ResourceUrl</c> is its canonical URL (RFC 8707), the same value that Identity.API
/// and the server get from the AppHost. Without it, the canonical URL is the endpoint under <c>Mcp:Url</c>.
/// </summary>
public static class McpServerUrl
{
    public static string? Endpoint(IConfiguration configuration) =>
        configuration["Mcp:Url"] is { Length: > 0 } url ? url.TrimEnd('/') + "/mcp" : null;

    public static string? Resource(IConfiguration configuration) =>
        configuration["Mcp:ResourceUrl"] is { Length: > 0 } url ? url : Endpoint(configuration);
}
