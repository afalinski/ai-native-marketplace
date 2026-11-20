namespace eShop.Identity.API.Services;

public static class TokenExchangeRules
{
    public static readonly IReadOnlyDictionary<string, (string SourceAudience, string TargetScope)> Allowed =
        new Dictionary<string, (string SourceAudience, string TargetScope)>
        {
            ["eshop-assistant"] = ("assistant", "eshop-mcp"),
            ["eshop-mcp"] = ("eshop-mcp", "orders"),
        };
}
