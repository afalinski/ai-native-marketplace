using System.ComponentModel.DataAnnotations;

namespace eShop.Assistant;

/// <summary>Validated at start: a missing or wrong limit stops the host instead of breaking every turn.</summary>
public sealed class AssistantOptions : IValidatableObject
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

    /// <summary>For a destructive tool, the read that the confirmation card shows before the user answers.</summary>
    public Dictionary<string, PreviewOptions> DestructivePreviews { get; set; } = [];

    /// <summary>How long a preview may take before the card is shown without it.</summary>
    [Range(1, 60)]
    public int PreviewTimeoutSeconds { get; set; } = 10;

    public string? AnthropicApiKey { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var (tool, preview) in DestructivePreviews)
        {
            // A preview runs without asking, so it must never be a tool that needs a card.
            if (string.IsNullOrWhiteSpace(preview.Tool) || DestructiveTools.Contains(preview.Tool))
            {
                yield return new ValidationResult(
                    $"DestructivePreviews:{tool}:Tool must name a tool that is not destructive.",
                    [nameof(DestructivePreviews)]);
            }
        }
    }
}

public sealed class PreviewOptions
{
    public string Tool { get; set; } = "";

    /// <summary>Argument of the preview tool, and the argument of the destructive call that fills it.</summary>
    public Dictionary<string, string> Arguments { get; set; } = [];
}
