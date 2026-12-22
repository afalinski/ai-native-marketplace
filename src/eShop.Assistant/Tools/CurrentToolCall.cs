using eShop.Assistant.Chat;

namespace eShop.Assistant.Tools;

public sealed record ToolCallInfo(
    string Sub, string ConversationId, string Tool, int OrderId, string Reason, string ToolCallId, IChatEventSink Sink)
{
    /// <summary>Set by the elicitation handler when it declined although the user said yes: what to report instead.</summary>
    public string? Refusal { get; set; }
}

/// <summary>
/// The approved destructive call that is running on the current async flow, or null.
/// The MCP client asks the elicitation handler on the flow of the tool call, so the handler sees it.
/// </summary>
public static class CurrentToolCall
{
    private static readonly AsyncLocal<ToolCallInfo?> Call = new();

    public static ToolCallInfo? Value
    {
        get => Call.Value;
        set => Call.Value = value;
    }
}
