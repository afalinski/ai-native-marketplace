using System.Security.Claims;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Policy;

public sealed class ToolPolicy(IOptions<AssistantOptions> options)
{
    private const string SupportRole = "support";
    private const string CustomerRole = "customer";

    private readonly AssistantOptions _options = options.Value;

    public string RoleOf(ClaimsPrincipal user) =>
        user.Claims.Any(c => (c.Type == "role" || c.Type == ClaimTypes.Role) && c.Value == SupportRole)
            ? SupportRole
            : CustomerRole;

    public IReadOnlyList<string> AllowedTools(string role) =>
        _options.Roles.TryGetValue(role, out var tools) ? tools : [];

    /// <summary>Every tool that at least one role may call.</summary>
    public IReadOnlyList<string> KnownTools() => _options.Roles.Values.SelectMany(tools => tools).Distinct().ToList();

    public PolicyDecision Check(string role, string toolName)
    {
        if (!AllowedTools(role).Contains(toolName))
        {
            return PolicyDecision.Denied;
        }

        return _options.DestructiveTools.Contains(toolName)
            ? PolicyDecision.NeedsApproval
            : PolicyDecision.Allowed;
    }
}
