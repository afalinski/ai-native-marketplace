namespace eShop.Identity.API.Services;

public static class TokenExchangeRules
{
    /// <summary>
    /// Which client may exchange which token for which scope. The subject token of eShop.Mcp is one that was
    /// issued for it, so its audience is the configured server URL. Without the URL it has no rule.
    /// </summary>
    public static IReadOnlyDictionary<string, (string SourceAudience, string TargetScope)> For(IConfiguration configuration)
    {
        var rules = new Dictionary<string, (string SourceAudience, string TargetScope)>
        {
            ["eshop-assistant"] = ("assistant", Config.McpScope),
        };

        if (Config.GetMcpResourceUrl(configuration) is { } mcpUrl)
        {
            rules["eshop-mcp"] = (mcpUrl, "orders");
        }

        return rules;
    }
}
