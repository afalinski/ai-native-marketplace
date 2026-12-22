using Anthropic;
using eShop.Assistant;
using eShop.Assistant.Api;
using eShop.Assistant.Approvals;
using eShop.Assistant.Chat;
using eShop.Assistant.Identity;
using eShop.Assistant.Llm;
using eShop.Assistant.Policy;
using eShop.Assistant.Prompts;
using eShop.Assistant.Tools;
using eShop.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Http.Resilience;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Fail closed: without Identity:Url the host has nobody to trust, so it does not start.
// This is not AddDefaultAuthentication: that one skips audience validation.
var identityUrl = builder.Configuration["Identity:Url"];
if (string.IsNullOrWhiteSpace(identityUrl))
{
    throw new InvalidOperationException("Identity:Url is not configured. The host cannot validate tokens without it.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = identityUrl;
        options.Audience = "assistant";
        options.RequireHttpsMetadata = false;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.RoleClaimType = "role";
        options.TokenValidationParameters.NameClaimType = "sub";
    });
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
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddSingleton<IApprovalGate, StoreApprovalGate>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<UserTokenAccessor>();
if (string.IsNullOrWhiteSpace(builder.Configuration["Mcp:Url"]))
{
    builder.Services.AddSingleton<IToolSource, NoToolSource>();
}
else
{
    // Never retry an exchange: keep timeout and circuit breaker only.
#pragma warning disable EXTEXP0001
    builder.Services
        .AddHttpClient<McpTokenExchanger>()
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(o => o.Retry.DisableForUnsafeHttpMethods());
#pragma warning restore EXTEXP0001
    builder.Services.AddSingleton<HostElicitationHandler>();
    builder.Services.AddScoped<McpToolSource>();
    builder.Services.AddScoped<IToolSource>(sp => sp.GetRequiredService<McpToolSource>());
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ChatService>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapChatEndpoints();

app.Run();

public partial class Program;
