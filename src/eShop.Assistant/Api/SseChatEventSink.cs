using System.Text.Json;
using eShop.Assistant.Chat;

namespace eShop.Assistant.Api;

/// <summary>Writes chat events to the HTTP response as Server-Sent Events, flushing after each one.</summary>
public sealed class SseChatEventSink(HttpResponse response) : IChatEventSink
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool Started { get; private set; }

    public async ValueTask WriteAsync(ChatEvent e, CancellationToken ct)
    {
        if (!Started)
        {
            Started = true;
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
        }

        var data = JsonSerializer.Serialize(e, e.GetType(), Json);
        await response.WriteAsync($"event: {e.Type}\ndata: {data}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }
}
