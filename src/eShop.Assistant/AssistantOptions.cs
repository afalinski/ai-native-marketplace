namespace eShop.Assistant;

public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    public string Model { get; set; } = "";
    public int MaxModelCalls { get; set; }
    public int TokenBudget { get; set; }
    public int MaxOutputTokens { get; set; }
    public int HistoryMessages { get; set; }
    public int ToolResultMaxChars { get; set; }
    public int ModelCallTimeoutSeconds { get; set; }
    public int MessagesPerMinute { get; set; }
    public int ApprovalTimeoutSeconds { get; set; }
    public Dictionary<string, string[]> Roles { get; set; } = [];
    public string[] DestructiveTools { get; set; } = [];
    public string? AnthropicApiKey { get; set; }
}
