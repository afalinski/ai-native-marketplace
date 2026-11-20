using eShop.Assistant.Chat;
using eShop.Assistant.Policy;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Api;

public sealed record ChatRequest(string? ConversationId, string? Message);

/// <summary>How the model is provided: "anthropic" (real model) or "scripted" (demo, Development only).</summary>
public sealed record AssistantMode(string Name);

public static class ChatEndpoints
{
    public const string ConversationIdHeader = "X-Conversation-Id";

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapPost("/chat", PostChat);
        api.MapGet("/info", GetInfo);
        return app;
    }

    private static async Task<IResult> PostChat(
        ChatRequest request, HttpContext http, ChatService chat, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(new { error = "The message is required." });
        }

        var response = http.Response;
        var sink = new SseChatEventSink(response);
        var conversationId = string.IsNullOrEmpty(request.ConversationId)
            ? Guid.NewGuid().ToString("N")
            : request.ConversationId;

        try
        {
            // The header is set before the first event. ChatService validates the user and the
            // conversation id before it writes anything, so a failure here still returns a plain status.
            response.Headers[ConversationIdHeader] = conversationId;
            await chat.RunAsync(http.User, conversationId, request.Message, sink, ct);
        }
        catch (InvalidOperationException) when (!sink.Started)
        {
            response.Headers.Remove(ConversationIdHeader);
            return Results.Unauthorized();
        }
        catch (ArgumentException) when (!sink.Started)
        {
            response.Headers.Remove(ConversationIdHeader);
            return Results.BadRequest(new { error = "The conversation id is not valid." });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The client went away.
        }

        return Results.Empty;
    }

    private static IResult GetInfo(
        HttpContext http, ToolPolicy policy, AssistantMode mode, IOptions<AssistantOptions> options)
    {
        var role = policy.RoleOf(http.User);
        return Results.Ok(new
        {
            mode = mode.Name,
            model = options.Value.Model,
            role,
            tools = policy.AllowedTools(role),
        });
    }
}
