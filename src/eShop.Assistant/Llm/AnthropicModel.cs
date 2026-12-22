using Anthropic;
using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

/// <summary>The one construction of the real model client, shared by the host and its contract test.</summary>
public static class AnthropicModel
{
    /// <param name="transport">Null for the SDK's own HTTP client. A test passes a fake one.</param>
    public static IChatClient Create(AssistantOptions options, TimeProvider time, HttpClient? transport = null)
    {
        var timeout = TimeSpan.FromSeconds(options.ModelCallTimeoutSeconds);
        var anthropic = transport is null
            ? new AnthropicClient { ApiKey = options.AnthropicApiKey, Timeout = timeout }
            : new AnthropicClient { ApiKey = options.AnthropicApiKey, Timeout = timeout, HttpClient = transport };
        return new TimeoutChatClient(anthropic.AsIChatClient(options.Model), timeout, time);
    }
}
