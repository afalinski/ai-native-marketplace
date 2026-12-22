using System.Reflection;
using System.Text.RegularExpressions;

namespace eShop.Assistant.Prompts;

public sealed partial class SystemPromptBuilder
{
    private const string ResourceName = "system.md";

    private readonly string _template;

    public SystemPromptBuilder() : this(LoadEmbeddedTemplate())
    {
    }

    public SystemPromptBuilder(string template)
    {
        _template = template;
    }

    public string Build(string role, IReadOnlyList<string> allowedTools)
    {
        var text = ToolBlockRegex().Replace(_template, match =>
            allowedTools.Contains(match.Groups["name"].Value) ? match.Groups["body"].Value : string.Empty);

        text = text.Replace("{{role}}", role).Replace("{{tools}}", string.Join(", ", allowedTools));

        if (text.Contains("{{", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The system prompt still has an unfilled placeholder.");
        }

        return text;
    }

    private static string LoadEmbeddedTemplate()
    {
        var assembly = typeof(SystemPromptBuilder).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(ResourceName, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"\{\{#(?<name>\w+)\}\}\r?\n?(?<body>.*?)\{\{/\k<name>\}\}\r?\n?", RegexOptions.Singleline)]
    private static partial Regex ToolBlockRegex();
}
