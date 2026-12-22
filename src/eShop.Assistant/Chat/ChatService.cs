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
    ILogger<ChatService> logger,
    TimeProvider? time = null)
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
            UserToolset? tools = null;
            // The preview tool is looked up when a card is about to be made, after the set is built.
            var previews = new DestructivePreviews(
                _options.DestructivePreviews, name => tools?.Find(name),
                TimeSpan.FromSeconds(_options.PreviewTimeoutSeconds), time ?? TimeProvider.System,
                _options.ToolResultMaxChars);
            tools = await UserToolset.BuildAsync(
                toolSource, user, policy, role,
                tool => new PolicyFunction(
                    tool, context, policy, gate, sink, logger, _options.ToolResultMaxChars, previews), ct);

            var system = prompts.Build(role, tools.AllowedNames);
            var userMessage = new ChatMessage(ChatRole.User, message);
            var messages = new List<ChatMessage> { new(ChatRole.System, system) };
            messages.AddRange(store.History(sub, id));
            messages.Add(userMessage);

            var chatOptions = new ChatOptions { Tools = tools.Allowed, MaxOutputTokens = _options.MaxOutputTokens };
            // Not disposed: the pipeline would dispose the model client, which outlives the turn.
            var client = ChatPipeline.Build(model, _options, tools.Hidden, out var budget);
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
