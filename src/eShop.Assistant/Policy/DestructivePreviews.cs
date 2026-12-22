using System.Text.Json;
using eShop.Assistant.Chat;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Policy;

/// <summary>
/// Reads what a destructive call is about to act on, for the confirmation card. The read is one of the user's own tools,
/// called through <see cref="PolicyFunction"/>: the role is checked, the call is logged and it shows in the trace.
/// The result goes to the card only, not to the model. It is untrusted data: it is shown, never followed.
/// </summary>
public sealed class DestructivePreviews(
    IReadOnlyDictionary<string, PreviewOptions> previews, Func<string, AIFunction?> findTool)
{
    private const string Failed = "The preview could not be loaded, so check the request yourself before you approve.";
    private const int MaxErrorChars = 300;

    /// <summary>Null when the tool has no preview configured. A failure is a preview that says so, never an exception.</summary>
    public async Task<ApprovalPreview?> FetchAsync(
        string tool, IReadOnlyDictionary<string, object?> args, string callId, CancellationToken ct)
    {
        if (!previews.TryGetValue(tool, out var preview))
        {
            return null;
        }

        var previewArgs = new AIFunctionArguments();
        foreach (var (name, from) in preview.Arguments)
        {
            if (!args.TryGetValue(from, out var value))
            {
                return Failure(preview.Tool, $"The request has no {from}.");
            }

            previewArgs[name] = value;
        }

        if (findTool(preview.Tool) is not { } function)
        {
            return Failure(preview.Tool, $"{preview.Tool} is not available.");
        }

        // Its own id: the trace pairs results with calls by id.
        var record = new CallRecord($"{callId}-preview");
        previewArgs.Context = new Dictionary<object, object?> { [typeof(CallRecord)] = record };
        var text = (await function.InvokeAsync(previewArgs, ct))?.ToString() ?? string.Empty;

        if (Read(record.Result) is not (var data, var message))
        {
            return Failure(preview.Tool, text);
        }

        if (!record.Ok)
        {
            return Failure(preview.Tool, message ?? text);
        }

        return data is { ValueKind: JsonValueKind.Object }
            ? new ApprovalPreview(preview.Tool, true, data, null)
            : Failure(preview.Tool, "The answer could not be read.");
    }

    private static ApprovalPreview Failure(string tool, string detail) =>
        new(tool, false, null, $"{Failed} {(detail.Length > MaxErrorChars ? detail[..MaxErrorChars] + "…" : detail)}");

    // A tool answers with its value, or, from an MCP server, with the value as JSON text inside a content block.
    private static (JsonElement? Data, string? Message)? Read(object? result)
    {
        if (result is null)
        {
            return null;
        }

        var json = result as JsonElement? ?? JsonSerializer.SerializeToElement(result, AIJsonUtilities.DefaultOptions);
        if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("structuredContent", out var structured)
            && structured.ValueKind == JsonValueKind.Object)
        {
            return (structured, null);
        }

        if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array && content.GetArrayLength() > 0)
        {
            json = content[0];
        }

        var text = json.ValueKind switch
        {
            JsonValueKind.String => json.GetString(),
            JsonValueKind.Object when json.TryGetProperty("$type", out _) || json.TryGetProperty("type", out _) =>
                json.TryGetProperty("text", out var t) ? t.GetString() : null,
            _ => null,
        };
        if (text is null)
        {
            return (json, null);
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return (document.RootElement.Clone(), text);
        }
        catch (JsonException)
        {
            return (null, text);
        }
    }
}

/// <summary>Lets a caller of <see cref="PolicyFunction"/> name the call in the trace and see how it went.</summary>
public sealed class CallRecord(string id)
{
    public string Id { get; } = id;
    public bool Ok { get; set; }
    public object? Result { get; set; }
}
