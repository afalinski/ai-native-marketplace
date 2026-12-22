using System.Security.Claims;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Tools;

public interface IToolSource
{
    Task<IReadOnlyList<AIFunction>> GetToolsAsync(ClaimsPrincipal user, CancellationToken ct);
}
