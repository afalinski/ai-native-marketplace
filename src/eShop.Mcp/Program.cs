using eShop.Mcp.Data;
using eShop.Mcp.Ordering;
using eShop.Mcp.Tools;
using eShop.ServiceDefaults;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using ModelContextProtocol.AspNetCore.Authentication;

using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddKeyedNpgsqlDataSource("catalogdb-readonly");
builder.AddKeyedNpgsqlDataSource("orderingdb-readonly");
builder.Services.AddSingleton(sp => new ReadOnlyDb(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("catalogdb-readonly"),
    sp.GetRequiredKeyedService<NpgsqlDataSource>("orderingdb-readonly")));

// Identity:Url and Identity:ClientSecret are read when the first token is requested, so the server starts without them.
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddHttpClient(ClientCredentialsTokenProvider.HttpClientName);
builder.Services.AddSingleton<ClientCredentialsTokenProvider>();
builder.Services.AddDataProtection();
builder.Services.AddSingleton<CancelConfirmation>();
builder.Services.AddOrderingClient();

// Fail closed: without Identity:Url the server would have nobody to trust, so it does not start.
var identityUrl = builder.Configuration["Identity:Url"];
if (string.IsNullOrWhiteSpace(identityUrl))
{
    throw new InvalidOperationException("Identity:Url is not configured. eShop.Mcp does not run without an authorization server.");
}

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.Authority = identityUrl;
        options.Audience = "eshop-mcp";
        options.RequireHttpsMetadata = false;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.RoleClaimType = "role";
    })
    .AddMcp(options =>
    {
        options.ResourceMetadata = new()
        {
            AuthorizationServers = { identityUrl },
            ScopesSupported = ["eshop-mcp"],
        };
    });
builder.Services.AddAuthorization();

builder.Services
    .AddMcpServer(options => options.ServerInfo = new() { Name = "eshop", Version = "1.0.0" })
    .WithHttpTransport()
    .AddAuthorizationFilters()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly()
    .WithPromptsFromAssembly();

var app = builder.Build();

// Fail before serving anything if either connection could write.
await ReadOnlyRoleGuard.EnsureAsync(app.Services.GetRequiredKeyedService<NpgsqlDataSource>("catalogdb-readonly"), CancellationToken.None);
await ReadOnlyRoleGuard.EnsureAsync(app.Services.GetRequiredKeyedService<NpgsqlDataSource>("orderingdb-readonly"), CancellationToken.None);

app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapMcp("/mcp").RequireAuthorization();

app.Run();

public partial class Program;
