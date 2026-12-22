using System.Text.Json;
using eShop.Assistant.Chat;
using eShop.Assistant.Policy;

namespace eShop.Assistant.Approvals;

/// <summary>
/// Puts the confirmation card on the stream and holds the tool call until the user answers or the approval expires.
/// Fails closed: a failure means "not approved". A cancelled request ends in <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class StoreApprovalGate(ApprovalStore store, ILogger<StoreApprovalGate> logger) : IApprovalGate
{
    public async Task<bool> RequestAsync(
        PolicyCallContext context,
        string toolCallId,
        string tool,
        IReadOnlyDictionary<string, object?> args,
        ApprovalPreview? preview,
        IChatEventSink sink,
        CancellationToken ct)
    {
        try
        {
            var approval = store.Create(context.Sub, context.ConversationId, toolCallId, tool, args, Status(preview));
            try
            {
                await sink.WriteAsync(new ConfirmRequiredEvent(approval.Id, approval.Tool, approval.Args, approval.ExpiresAt, preview), ct);
            }
            catch
            {
                // Nobody got the card: close the approval, or it blocks the conversation until it expires.
                await store.WaitAsync(approval.Id, new CancellationToken(canceled: true));
                throw;
            }

            var approved = await store.WaitAsync(approval.Id, ct);

            // The store answers "no" to a cancelled wait. Nobody is left to tell, so end the run here.
            ct.ThrowIfCancellationRequested();
            return approved;
        }
        catch when (ct.IsCancellationRequested)
        {
            // PolicyFunction never gets to log this call, so write its audit line here.
            logger.LogInformation("ToolCall {User} {Role} {Tool} {Decision}", context.Sub, context.Role, tool, "Cancelled");
            throw;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Approval for {Tool} failed for {User}", tool, context.Sub);
            return false;
        }
    }

    private static string? Status(ApprovalPreview? preview) =>
        preview is { Ok: true, Data: { ValueKind: JsonValueKind.Object } data }
            && data.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
                ? status.GetString()
                : null;
}
