namespace eShop.Assistant.Approvals;

/// <summary>A destructive tool call that waits for, or has received, the user's answer.</summary>
public sealed record PendingApproval(
    Guid Id,
    string Sub,
    string ConversationId,
    string Tool,
    IReadOnlyDictionary<string, object?> Args,
    DateTimeOffset ExpiresAt);
