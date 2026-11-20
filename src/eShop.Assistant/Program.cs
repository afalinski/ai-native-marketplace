using Anthropic;
using eShop.Assistant;
using eShop.Assistant.Api;
using eShop.Assistant.Chat;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using eShop.Assistant.Tools;
using eShop.ServiceDefaults;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddDefaultAuthentication();
builder.Services.AddAuthorization();
builder.Services.Configure<AssistantOptions>(builder.Configuration.GetSection(AssistantOptions.Section));

var assistant = builder.Configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>() ?? new AssistantOptions();

if (!string.IsNullOrWhiteSpace(assistant.AnthropicApiKey))
{
    builder.Services.AddSingleton(new AssistantMode("anthropic"));
    builder.Services.AddSingleton<IChatClient>(
        new AnthropicClient { ApiKey = assistant.AnthropicApiKey }.AsIChatClient(assistant.Model));
}
else if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton(new AssistantMode("scripted"));
    builder.Services.AddScoped<IChatClient, DemoChatClient>();
}
else
{
    throw new InvalidOperationException(
        "No model is configured. Set Assistant:AnthropicApiKey, or run in the Development environment for the scripted demo mode.");
}

builder.Services.AddSingleton<ToolPolicy>();
builder.Services.AddSingleton<SystemPromptBuilder>();
builder.Services.AddSingleton<ConversationStore>();
builder.Services.AddSingleton<IApprovalGate, DenyingApprovalGate>();
builder.Services.AddSingleton<IToolSource, NoToolSource>();
builder.Services.AddScoped<ChatService>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapChatEndpoints();

app.Run();

public partial class Program;
