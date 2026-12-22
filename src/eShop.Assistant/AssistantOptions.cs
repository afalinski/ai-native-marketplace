using System.ComponentModel.DataAnnotations;

namespace eShop.Assistant;

/// <summary>Validated at start: a missing or wrong limit stops the host instead of breaking every turn.</summary>
public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    public string Model { get; set; } = "";

    /// <summary>The longest user message. The token budget is checked before a call, so the input needs its own cap.</summary>
    [Range(1, 100_000)]
    public int MaxMessageChars { get; set; } = 4000;

    [Range(1, 50)]
    public int MaxModelCalls { get; set; }

    [Range(1, 1_000_000)]
    public int TokenBudget { get; set; }

    [Range(1, 64_000)]
    public int MaxOutputTokens { get; set; }

    [Range(1, 200)]
    public int HistoryMessages { get; set; }

    [Range(1, 100_000)]
    public int ToolResultMaxChars { get; set; }

    [Range(1, 600)]
    public int ModelCallTimeoutSeconds { get; set; }

    [Range(1, 1000)]
    public int MessagesPerMinute { get; set; }

    [Range(1, 3600)]
    public int ApprovalTimeoutSeconds { get; set; }

    /// <summary>Conversations are kept in memory, so both their number per user and their idle life are bounded.</summary>
    [Range(1, 1000)]
    public int MaxConversationsPerUser { get; set; } = 20;

    [Range(1, 1440)]
    public int ConversationIdleMinutes { get; set; } = 120;

    public Dictionary<string, string[]> Roles { get; set; } = [];
    public string[] DestructiveTools { get; set; } = [];
    public string? AnthropicApiKey { get; set; }
}
