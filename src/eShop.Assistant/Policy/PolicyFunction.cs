using System.Text.Json;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace eShop.Assistant.Policy;

/// <summary>
/// Wraps one tool: enforces the role allowlist, asks the approval gate for destructive tools,
/// logs every call, caps the result size and emits trace events.
/// </summary>
public sealed class PolicyFunction(
    AIFunction inner,
    PolicyCallContext context,
    ToolPolicy policy,
    IApprovalGate gate,
    IChatEventSink sink,
    ILogger logger,
    int maxResultChars) : DelegatingAIFunction(inner)
{
    private const string TruncatedMarker = "…[truncated]";

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var id = FunctionInvokingChatClient.CurrentContext?.CallContent.CallId ?? Guid.NewGuid().ToString();
        var args = arguments.ToDictionary(a => a.Key, a => a.Value);
        var decision = policy.Check(context.Role, Name);

        if (decision == PolicyDecision.Denied)
        {
            return await DenyAsync(id, args, "host", $"denied: {Name} is not allowed for role {context.Role}", cancellationToken);
        }

        if (decision == PolicyDecision.NeedsApproval)
        {
            var approved = await gate.RequestAsync(context, id, Name, args, sink, cancellationToken);
            if (!approved)
            {
                return await DenyAsync(id, args, "approval", $"denied: {Name} was not approved", cancellationToken);
            }
        }

        var decisionText = decision == PolicyDecision.NeedsApproval ? "approved" : "allowed";
        logger.LogInformation("ToolCall {User} {Role} {Tool} {Decision}", context.Sub, context.Role, Name, decision == PolicyDecision.NeedsApproval ? "Approved" : "Allowed");
        await sink.WriteAsync(new ToolCallEvent(id, Name, args, decisionText, null), cancellationToken);

        string text;
        var ok = true;
        try
        {
            // Lets the elicitation handler match the server's question against the approval of this very call.
            if (decision == PolicyDecision.NeedsApproval
                && ApprovalStore.OrderId(args) is { } orderId
                && ApprovalStore.Reason(args) is { } reason)
            {
                CurrentToolCall.Value = new(context.Sub, Name, orderId, reason, id, sink);
            }

            var result = await base.InvokeCoreAsync(arguments, cancellationToken);
            text = Truncate(result switch
            {
                null => string.Empty,
                string s => s,
                JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? string.Empty,
                _ => JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions),
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            ok = false;
            // Only messages written for the model pass through. Others, such as transport and token exchange
            // failures, can carry URLs or server details, and this text also goes to the client.
            if (ex is ArgumentException or JsonException or McpException)
            {
                text = Truncate($"error: {ex.Message}");
            }
            else
            {
                logger.LogError(ex, "Tool {Tool} failed for {User}", Name, context.Sub);
                text = "error: the tool call failed";
            }
        }
        finally
        {
            CurrentToolCall.Value = null;
        }

        await sink.WriteAsync(new ToolResultEvent(id, ok, text), cancellationToken);
        return text;
    }

    private async ValueTask<object?> DenyAsync(string id, Dictionary<string, object?> args, string layer, string text, CancellationToken ct)
    {
        logger.LogInformation("ToolCall {User} {Role} {Tool} {Decision}", context.Sub, context.Role, Name, "Denied");
        await sink.WriteAsync(new ToolCallEvent(id, Name, args, "denied", layer), ct);
        return text;
    }

    private string Truncate(string text) =>
        text.Length > maxResultChars ? text[..maxResultChars] + TruncatedMarker : text;
}
