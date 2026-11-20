namespace eShop.Assistant.Chat;

public abstract record ChatEvent(string Type);

public sealed record ToolCallEvent(
    string Id,
    string Name,
    IReadOnlyDictionary<string, object?> Arguments,
    string Decision,
    string? Layer) : ChatEvent("tool_call");

public sealed record ToolResultEvent(string Id, bool Ok, string Text) : ChatEvent("tool_result");

public sealed record TextEvent(string Delta) : ChatEvent("text");

public sealed record ConfirmRequiredEvent(
    Guid ApprovalId,
    string Tool,
    IReadOnlyDictionary<string, object?> Arguments,
    DateTimeOffset ExpiresAt) : ChatEvent("confirm_required");

public sealed record LimitReachedEvent(string Limit) : ChatEvent("limit_reached");

public sealed record ErrorEvent(string Message) : ChatEvent("error");

public sealed record DoneEvent() : ChatEvent("done");
