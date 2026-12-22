using System.Globalization;
using System.Threading.RateLimiting;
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
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

const string UiCorsPolicy = "assistant-ui";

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
        // Plain HTTP metadata is for local runs only: Development, or an Identity.API on this machine.
        options.RequireHttpsMetadata = !(builder.Environment.IsDevelopment() || new Uri(identityUrl).IsLoopback);
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.RoleClaimType = RoleNames.ClaimType;
        options.TokenValidationParameters.NameClaimType = "sub";
    });
builder.Services.AddAuthorization();

// A fixed window per user. It is in memory, like the conversations and the approvals.
var rateWindow = TimeSpan.FromMinutes(1);
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.OnRejected = (context, _) =>
    {
        context.HttpContext.Response.Headers.RetryAfter =
            ((int)rateWindow.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
    limiter.AddPolicy(ChatEndpoints.ChatRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst("sub")?.Value ?? string.Empty,
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = http.RequestServices.GetRequiredService<IOptions<AssistantOptions>>().Value.MessagesPerMinute,
            Window = rateWindow,
            QueueLimit = 0,
        }));
});

// Without a configured UI origin there is no CORS policy at all, so no other origin can call the API.
var uiOrigin = builder.Configuration["AssistantUi:Origin"]?.TrimEnd('/');
if (!string.IsNullOrWhiteSpace(uiOrigin))
{
    // Only one exact web origin: no wildcard, path or user name.
    if (!Uri.TryCreate(uiOrigin, UriKind.Absolute, out var parsed)
        || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        || uiOrigin.Contains('*')
        || parsed.UserInfo.Length > 0
        || !string.Equals(parsed.GetLeftPart(UriPartial.Authority), uiOrigin, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("AssistantUi:Origin must be an absolute http or https origin, such as https://host:port.");
    }

    builder.Services.AddCors(cors => cors.AddPolicy(UiCorsPolicy, policy => policy
        .WithOrigins(uiOrigin)
        .WithMethods(HttpMethods.Get, HttpMethods.Post)
        .WithHeaders(HeaderNames.Authorization, HeaderNames.ContentType, ChatEndpoints.ConversationIdHeader)
        .WithExposedHeaders(ChatEndpoints.ConversationIdHeader)));
}
builder.Services.AddOptions<AssistantOptions>()
    .Bind(builder.Configuration.GetSection(AssistantOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var assistant = builder.Configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>() ?? new AssistantOptions();

if (!string.IsNullOrWhiteSpace(assistant.AnthropicApiKey))
{
    builder.Services.AddSingleton(new AssistantMode("anthropic"));
    var modelTimeout = TimeSpan.FromSeconds(assistant.ModelCallTimeoutSeconds);
    var anthropic = new AnthropicClient { ApiKey = assistant.AnthropicApiKey, Timeout = modelTimeout };
    builder.Services.AddSingleton<IChatClient>(sp => new TimeoutChatClient(
        anthropic.AsIChatClient(assistant.Model), modelTimeout, sp.GetRequiredService<TimeProvider>()));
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

// CORS goes first: a preflight carries no token.
if (!string.IsNullOrWhiteSpace(uiOrigin))
{
    app.UseCors(UiCorsPolicy);
}

app.UseAuthentication();
app.UseAuthorization();
// After authentication, so that the limit is counted per user.
app.UseRateLimiter();

app.MapDefaultEndpoints();
app.MapChatEndpoints();

app.Run();

public partial class Program;
