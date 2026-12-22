using eShop.Assistant.Chat;

namespace eShop.Assistant.Policy;

public sealed class DenyingApprovalGate : IApprovalGate
{
    public Task<bool> RequestAsync(
        PolicyCallContext context,
        string toolCallId,
        string tool,
        IReadOnlyDictionary<string, object?> args,
        ApprovalPreview? preview,
        IChatEventSink sink,
        CancellationToken ct) => Task.FromResult(false);
}
