using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using ModelContextProtocol.Protocol;

namespace eShop.Assistant.Tools;

/// <summary>
/// Answers the confirmation question of eShop.Mcp. It says yes only when the user approved exactly the running call,
/// only when the question names the order of that call, and only once per approval.
/// </summary>
public sealed partial class HostElicitationHandler(ApprovalStore store)
{
    private const string ConfirmKey = "confirm";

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
            || property is not ElicitRequestParams.BooleanSchema
            || !AsksAbout(request.Message, call.OrderId)
            || !store.TryConsumeForElicitation(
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

    // The first "order #N" is what the question is about. A later one can come from the reason or the buyer name.
    private static bool AsksAbout(string? message, int orderId) =>
        message is not null
        && OrderReference().Match(message) is { Success: true } match
        && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var asked)
        && asked == orderId;

    [GeneratedRegex(@"\border\s*#\s*([0-9]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OrderReference();

    private static ElicitResult Decline() => new() { Action = "decline" };
}
