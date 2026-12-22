using eShop.Assistant.Chat;

namespace eShop.Assistant.Policy;

public sealed record PolicyCallContext(string Sub, string Role, string ConversationId);

public interface IApprovalGate
{
    Task<bool> RequestAsync(
        PolicyCallContext context,
        string toolCallId,
        string tool,
        IReadOnlyDictionary<string, object?> args,
        ApprovalPreview? preview,
        IChatEventSink sink,
        CancellationToken ct);
}
