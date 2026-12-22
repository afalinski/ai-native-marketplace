using eShop.Mcp;
using eShop.Mcp.Data;
using eShop.Mcp.Ordering;
using eShop.Mcp.Resources;
using eShop.Mcp.Tools;
using eShop.ServiceDefaults;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol.AspNetCore.Authentication;

using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddKeyedNpgsqlDataSource("catalogdb-readonly");
builder.AddKeyedNpgsqlDataSource("orderingdb-readonly");
builder.Services.AddSingleton(sp => new ReadOnlyDb(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("catalogdb-readonly"),
    sp.GetRequiredKeyedService<NpgsqlDataSource>("orderingdb-readonly")));

// Identity:ClientSecret is read when a token is exchanged, so the server starts without it.
builder.Services.AddHttpContextAccessor();
builder.Services.AddOrderingTokenExchanger();
builder.Services.AddDataProtection();
builder.Services.AddSingleton<CancelConfirmation>();
builder.Services.AddOrderingClient();

// Fail closed: without Identity:Url the server would have nobody to trust, so it does not start.
var identityUrl = builder.Configuration["Identity:Url"];
if (string.IsNullOrWhiteSpace(identityUrl))
{
    throw new InvalidOperationException("Identity:Url is not configured. eShop.Mcp does not run without an authorization server.");
}

// The canonical URL of this server (RFC 8707). Tokens must be issued for it, and the resource metadata names it,
// so both come from this one value. Fail closed: without it no audience could be checked.
var resourceUrl = builder.Configuration["Mcp:ResourceUrl"];
if (!Uri.TryCreate(resourceUrl, UriKind.Absolute, out var resourceUri)
    || (resourceUri.Scheme != Uri.UriSchemeHttp && resourceUri.Scheme != Uri.UriSchemeHttps))
{
    throw new InvalidOperationException("Mcp:ResourceUrl is missing or is not an absolute http or https URL. eShop.Mcp does not run without its canonical URL.");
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
        options.Audience = resourceUrl;
        // Plain HTTP metadata is for local runs only: Development, or an Identity.API on this machine.
        options.RequireHttpsMetadata = !(builder.Environment.IsDevelopment() || new Uri(identityUrl).IsLoopback);
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.RoleClaimType = McpRoles.ClaimType;
    })
    .AddMcp(options =>
    {
        options.ResourceMetadata = new()
        {
            Resource = resourceUrl,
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
    .WithPromptsFromAssembly()
    .WithCompleteHandler(EShopResources.CompleteAsync);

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
