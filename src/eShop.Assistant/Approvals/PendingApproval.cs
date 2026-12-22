namespace eShop.Assistant.Approvals;

/// <summary>A destructive tool call that waits for, or has received, the user's answer.</summary>
public sealed record PendingApproval(
    Guid Id,
    string Sub,
    string ConversationId,
    string ToolCallId,
    string Tool,
    IReadOnlyDictionary<string, object?> Args,
    DateTimeOffset ExpiresAt,
    // The order status that the card showed. Null when there was no preview to read it from.
    string? ShownStatus = null);
