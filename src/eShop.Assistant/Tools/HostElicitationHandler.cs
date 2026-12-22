using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using ModelContextProtocol.Protocol;

namespace eShop.Assistant.Tools;

/// <summary>
/// Answers the confirmation question of eShop.Mcp. It says yes only when the user approved exactly the running call,
/// only when the question is to cancel the order of that call and names no other, only when it names the status that
/// the card showed (if the card had one), and only once per approval.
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
            || !AsksAbout(request.Message, call.OrderId))
        {
            return Decline();
        }

        // The user said yes to the status on the card. The server's question must name that one and no other.
        if (store.ShownStatus(call.Sub, call.ConversationId, call.ToolCallId, call.Tool, call.OrderId, call.Reason) is { } shown)
        {
            var asked = Status().Matches(request.Message!).Select(m => m.Groups["status"].Value).ToList();
            if (asked.Count == 0 || asked.Any(status => status != shown))
            {
                var other = asked.FirstOrDefault(status => status != shown);
                call.Refusal = other is null
                    ? $"Not cancelled: the server's question does not name the status {shown} that the card showed; ask the user again."
                    : $"Not cancelled: the order status is {other}, but the card showed {shown}; ask the user again.";
                return Decline();
            }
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

    // The question must be "cancel order #N" for the approved N, and must not mention another order anywhere:
    // not "and #8", not in the reason. Words may come before it, such as a note that the status changed.
    private static bool AsksAbout(string? message, int orderId)
    {
        if (message is null)
        {
            return false;
        }

        var references = OrderReference().Matches(message);
        var question = CancelQuestion().Match(message);
        return question.Success
            && references.Count > 0
            && references[0].Index == question.Groups["order"].Index
            && references.All(r =>
                int.TryParse(r.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var asked)
                && asked == orderId);
    }

    // "#8", "order #8" and "order 8".
    [GeneratedRegex(@"(?:\border\s*#?|#)\s*([0-9]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OrderReference();

    [GeneratedRegex(@"\bcancel\s+(?<order>order)\s*#\s*[0-9]+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CancelQuestion();

    // "status Submitted?" as CancelOrderTool.BuildMessage writes it. A buyer name or a reason that imitates it with
    // another status makes the host decline, which is the safe side.
    [GeneratedRegex(@"\bstatus\s+(?<status>[A-Za-z]+)\s*\?", RegexOptions.CultureInvariant)]
    private static partial Regex Status();

    private static ElicitResult Decline() => new() { Action = "decline" };
}
