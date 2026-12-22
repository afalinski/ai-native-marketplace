using System.Text.Json;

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
    DateTimeOffset ExpiresAt,
    ApprovalPreview? Preview = null) : ChatEvent("confirm_required");

/// <summary>
/// What the host read before it asked: the data of the read tool, or a note that says why there is none.
/// </summary>
public sealed record ApprovalPreview(string Tool, bool Ok, JsonElement? Data, string? Note);

public sealed record LimitReachedEvent(string Limit) : ChatEvent("limit_reached");

public sealed record ErrorEvent(string Message) : ChatEvent("error");

public sealed record DoneEvent() : ChatEvent("done");
