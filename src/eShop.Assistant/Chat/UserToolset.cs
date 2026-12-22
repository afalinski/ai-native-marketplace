using System.Security.Claims;
using eShop.Assistant.Policy;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Chat;

/// <summary>
/// The tools of one turn, all wrapped. Allowed tools are offered to the model. Hidden tools can be called, so that the
/// call is checked and logged, but the model is not told about them.
/// </summary>
public sealed record UserToolset(List<AITool> Allowed, List<AITool> Hidden)
{
    /// <summary>The names for the system prompt.</summary>
    public IReadOnlyList<string> AllowedNames => Allowed.Select(t => t.Name).ToList();

    /// <summary>A wrapped tool by name, allowed or hidden: a hidden one still denies and logs.</summary>
    public AIFunction? Find(string name) =>
        Allowed.Concat(Hidden).OfType<AIFunction>().FirstOrDefault(t => t.Name == name);

    public static async Task<UserToolset> BuildAsync(
        IToolSource toolSource, ClaimsPrincipal user, ToolPolicy policy, string role,
        Func<AIFunction, AIFunction> wrap, CancellationToken ct)
    {
        var allowedByRole = policy.AllowedTools(role);
        var listed = await toolSource.GetToolsAsync(user, ct);

        var allowed = new List<AITool>();
        var hidden = new List<AITool>();
        foreach (var tool in listed)
        {
            (allowedByRole.Contains(tool.Name) ? allowed : hidden).Add(wrap(tool));
        }

        // The server does not list tools the user may not call. Without a placeholder, a call to one would be
        // rejected as an unknown function, with no trace event and no audit line.
        var listedNames = listed.Select(t => t.Name).ToHashSet();
        hidden.AddRange(policy.KnownTools()
            .Where(name => !listedNames.Contains(name))
            .Select(name => wrap(new UnavailableFunction(name))));

        return new UserToolset(allowed, hidden);
    }
}
