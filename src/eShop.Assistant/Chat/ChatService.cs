using System.Security.Claims;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using eShop.Assistant.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.Chat;

public sealed class ChatService(
    IChatClient model,
    IToolSource toolSource,
    ToolPolicy policy,
    SystemPromptBuilder prompts,
    ConversationStore store,
    IApprovalGate gate,
    IOptions<AssistantOptions> options,
    ILogger<ChatService> logger)
{
    private readonly AssistantOptions _options = options.Value;

    public async Task<string> RunAsync(
        ClaimsPrincipal user, string? conversationId, string message, IChatEventSink sink, CancellationToken ct)
    {
        var sub = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(sub))
        {
            throw new MissingSubjectException();
        }

        var id = store.GetOrCreate(sub, conversationId);

        try
        {
            var role = policy.RoleOf(user);
            var context = new PolicyCallContext(sub, role, id);
            var allowedNames = policy.AllowedTools(role);

            var source = await toolSource.GetToolsAsync(user, ct);
            var allowed = new List<AITool>();
            var hidden = new List<AITool>();
            foreach (var tool in source)
            {
                (allowedNames.Contains(tool.Name) ? allowed : hidden).Add(Wrap(tool));
            }

            // The server does not list tools the user may not call. Without a placeholder, a call to one would be
            // rejected as an unknown function, with no trace event and no audit line. Placeholders are never
            // advertised: the model is not told about tools that cannot work.
            var listed = source.Select(t => t.Name).ToHashSet();
            hidden.AddRange(policy.KnownTools().Where(name => !listed.Contains(name)).Select(name => Wrap(new UnavailableFunction(name))));

            PolicyFunction Wrap(AIFunction tool) =>
                new(tool, context, policy, gate, sink, logger, _options.ToolResultMaxChars);

            var system = prompts.Build(role, allowed.Select(t => t.Name).ToList());
            var userMessage = new ChatMessage(ChatRole.User, message);
            var messages = new List<ChatMessage> { new(ChatRole.System, system) };
            messages.AddRange(store.History(sub, id));
            messages.Add(userMessage);

            var chatOptions = new ChatOptions { Tools = allowed, MaxOutputTokens = _options.MaxOutputTokens };
            using var client = ChatPipeline.Build(model, _options, hidden, out var budget);
            budget.ResetTurn();

            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in client.GetStreamingResponseAsync(messages, chatOptions, ct))
            {
                updates.Add(update);
                foreach (var text in update.Contents.OfType<TextContent>())
                {
                    if (!string.IsNullOrEmpty(text.Text))
                    {
                        await sink.WriteAsync(new TextEvent(text.Text), ct);
                    }
                }
            }

            store.Append(sub, id, updates.ToChatResponse().Messages.Prepend(userMessage));
        }
        catch (TurnLimitExceededException ex)
        {
            logger.LogWarning("Turn limit {Limit} reached for {User}", ex.Limit, sub);
            await sink.WriteAsync(new LimitReachedEvent(ex.Limit), CancellationToken.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Chat run failed for {User}", sub);
            await sink.WriteAsync(new ErrorEvent("Something went wrong. Please try again."), CancellationToken.None);
        }

        await sink.WriteAsync(new DoneEvent(), CancellationToken.None);
        return id;
    }
}
