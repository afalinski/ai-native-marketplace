namespace eShop.Assistant.Chat;

public abstract record ChatEvent(string Type);

public sealed record ToolCallEvent(
    string Id,
    string Name,
    IReadOnlyDictionary<string, object?> Arguments,
    string Decision,
    string? Layer) : ChatEvent("tool_call");

public sealed record ToolResultEvent(string Id, bool Ok, string Text) : ChatEvent("tool_result");
