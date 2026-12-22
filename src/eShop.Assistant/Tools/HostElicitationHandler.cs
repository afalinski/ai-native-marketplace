using System.Text.Json;
using System.Text.Json.Nodes;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using ModelContextProtocol.Protocol;

namespace eShop.Assistant.Tools;

/// <summary>
/// Answers the confirmation question of eShop.Mcp. It says yes only when the user approved exactly the running call,
/// only when the question is about that tool and order, only when it is about the status that the card showed (if the
/// card had one), and only once per approval. It reads these facts from the request's <c>_meta</c>, never from the
/// message, which is text for a human.
/// </summary>
public sealed class HostElicitationHandler(ApprovalStore store)
{
    private const string ConfirmKey = "confirm";
    private const string FactsMetaKey = "io.github.afalinski.eshop/cancel";

    public async ValueTask<ElicitResult> HandleAsync(ElicitRequestParams? request, CancellationToken ct)
    {
        if (CurrentToolCall.Value is not { } call)
        {
            return Decline();
        }

        if (request?.Message is { } message)
        {
            await call.Sink.WriteAsync(new ToolResultEvent(call.ToolCallId, true, message), ct);
        }

        // Check the question before consuming: an approval is for a yes/no "confirm" and nothing else.
        if (request?.RequestedSchema?.Properties is not { Count: 1 } properties
            || !properties.TryGetValue(ConfirmKey, out var property)
            || property is not ElicitRequestParams.BooleanSchema)
        {
            return Decline();
        }

        if (StatusAskedAbout(request.Meta, call) is not { } status)
        {
            call.Refusal = "Not cancelled: the server's question does not match the approved order; ask the user again.";
            return Decline();
        }

        // The user said yes to the status on the card, not to any other.
        if (store.ShownStatus(call.Sub, call.ConversationId, call.ToolCallId, call.Tool, call.OrderId, call.Reason) is { } shown
            && status != shown)
        {
            call.Refusal = $"Not cancelled: the order status is {status}, but the card showed {shown}; ask the user again.";
            return Decline();
        }

        if (!store.TryConsumeForElicitation(
                call.Sub, call.ConversationId, call.ToolCallId, call.Tool, call.OrderId, call.Reason))
        {
            return Decline();
        }

        return new ElicitResult
        {
            Action = "accept",
            Content = new Dictionary<string, JsonElement> { [ConfirmKey] = JsonSerializer.SerializeToElement(true) },
        };
    }

    // The status in the facts, or null unless they are complete and name the tool and the order of the running call.
    // The status goes into text that the model reads, so it must be one word of letters.
    private static string? StatusAskedAbout(JsonObject? meta, ToolCallInfo call) =>
        meta?[FactsMetaKey] is JsonObject facts
        && facts["tool"] is JsonValue tool && tool.TryGetValue<string>(out var name) && name == call.Tool
        && facts["orderId"] is JsonValue order && order.TryGetValue<int>(out var orderId) && orderId == call.OrderId
        && facts["status"] is JsonValue value && value.TryGetValue<string>(out var status) && status.Length > 0 && status.All(char.IsAsciiLetter)
            ? status
            : null;

    private static ElicitResult Decline() => new() { Action = "decline" };
}
