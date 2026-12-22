using System.Text.Json;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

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
    int maxResultChars,
    DestructivePreviews? previews = null) : DelegatingAIFunction(inner)
{
    private const string TruncatedMarker = "…[truncated]";

    internal static readonly JsonSerializerOptions CompactJson = new(AIJsonUtilities.DefaultOptions) { WriteIndented = false };

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var record = arguments.Context?.TryGetValue(typeof(CallRecord), out var value) == true ? value as CallRecord : null;
        var id = record?.Id ?? FunctionInvokingChatClient.CurrentContext?.CallContent.CallId ?? Guid.NewGuid().ToString();
        var args = arguments.ToDictionary(a => a.Key, a => a.Value);
        var decision = policy.Check(context.Role, Name);

        if (decision == PolicyDecision.Denied)
        {
            return await DenyAsync(id, args, DenialLayers.Host, $"denied: {Name} is not allowed for role {context.Role}", cancellationToken);
        }

        // Nothing can run, so there is nothing to ask the user to approve.
        if (decision == PolicyDecision.NeedsApproval && InnerFunction is UnavailableFunction)
        {
            return await DenyAsync(id, args, DenialLayers.Host, $"error: {Name} is not available", cancellationToken);
        }

        if (decision == PolicyDecision.NeedsApproval)
        {
            // Read before the card is made, so that the time to answer does not include the read.
            var preview = previews is null ? null : await previews.FetchAsync(Name, args, id, sink, cancellationToken);
            var approved = await gate.RequestAsync(context, id, Name, args, preview, sink, cancellationToken);
            if (!approved)
            {
                return await DenyAsync(id, args, DenialLayers.Approval, $"denied: {Name} was not approved", cancellationToken);
            }
        }

        var decisionText = decision == PolicyDecision.NeedsApproval ? ToolDecisions.Approved : ToolDecisions.Allowed;
        logger.LogInformation("ToolCall {User} {Role} {Tool} {Decision}", context.Sub, context.Role, Name, decision == PolicyDecision.NeedsApproval ? "Approved" : "Allowed");
        await sink.WriteAsync(new ToolCallEvent(id, Name, args, decisionText, null), cancellationToken);

        string text;
        var ok = true;
        ToolCallInfo? elicitation = null;
        try
        {
            // Lets the elicitation handler match the server's question against the approval of this very call.
            if (decision == PolicyDecision.NeedsApproval
                && ApprovalStore.OrderId(args) is { } orderId
                && ApprovalStore.Reason(args) is { } reason)
            {
                elicitation = new(context.Sub, context.ConversationId, Name, orderId, reason, id, sink);
                CurrentToolCall.Value = elicitation;
            }

            var result = await base.InvokeCoreAsync(arguments, cancellationToken);
            // McpClientTool does not throw when the server reports a failure; it returns the result with isError set.
            ok = !IsErrorResult(result);
            if (record is not null)
            {
                record.Ok = ok;
                record.Result = result;
            }

            text = Truncate(result switch
            {
                null => string.Empty,
                string s => s,
                JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? string.Empty,
                // An MCP result with structuredContent has the same value in a text block too: the model gets it once.
                JsonElement { ValueKind: JsonValueKind.Object } e when ok && e.TryGetProperty("structuredContent", out var structured)
                    && structured.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                    => JsonSerializer.Serialize(structured, CompactJson),
                _ => JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions),
            });

            // The server only sees a decline and would say that the user did not confirm, which is not what happened.
            if (elicitation?.Refusal is { } refusal)
            {
                ok = false;
                text = refusal;
            }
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
                // A destructive request may have reached the server before the failure.
                text = decision == PolicyDecision.NeedsApproval
                    ? $"error: {Name} failed; the outcome is unknown — check with get_order"
                    : "error: the tool call failed";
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
        await sink.WriteAsync(new ToolCallEvent(id, Name, args, ToolDecisions.Denied, layer), ct);
        return text;
    }

    private static bool IsErrorResult(object? result) => result switch
    {
        CallToolResult r => r.IsError == true,
        JsonElement { ValueKind: JsonValueKind.Object } e =>
            e.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True,
        _ => false,
    };

    private string Truncate(string text) =>
        text.Length > maxResultChars ? text[..maxResultChars] + TruncatedMarker : text;
}
