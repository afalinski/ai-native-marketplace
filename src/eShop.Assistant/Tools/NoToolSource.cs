using System.Security.Claims;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Tools;

public sealed class NoToolSource : IToolSource
{
    public Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AIFunction>>([]);
}
