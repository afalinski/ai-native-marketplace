#nullable enable
using System.Collections.Generic;
using System.Net.Http;
using eShop.Mcp.Ordering;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

using ModelContextProtocol.Client;

namespace eShop.Mcp.FunctionalTests;

public sealed class McpServerFactory : WebApplicationFactory<Program>
{
    private readonly string _catalogCs;
    private readonly string _orderingCs;
    private readonly IOrderingCommands? _ordering;

    private readonly bool _resourceUrlConfigured;

    public McpServerFactory(string catalogCs, string orderingCs, IOrderingCommands? ordering = null, bool resourceUrlConfigured = true)
    {
        _resourceUrlConfigured = resourceUrlConfigured;
        _catalogCs = catalogCs;
        _orderingCs = orderingCs;
        _ordering = ordering;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:catalogdb-readonly", _catalogCs);
        builder.UseSetting("ConnectionStrings:orderingdb-readonly", _orderingCs);
        builder.UseSetting("Identity:Url", "https://identity.test");
        if (_resourceUrlConfigured)
        {
            builder.UseSetting("Mcp:ResourceUrl", TestTokens.ResourceUrl);
        }

        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.ConfigurationManager = null;
                options.Configuration = null;
                options.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
                options.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
            });
        });

        if (_ordering is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOrderingCommands>();
                services.AddSingleton(_ordering);
            });
        }
    }

    public async Task<McpClient> CreateClientAsync(McpClientOptions? options = null, string? role = "support", string audience = TestTokens.ResourceUrl,
        DelegatingHandler? handler = null)
    {
        var transportOptions = new HttpClientTransportOptions
        {
            Endpoint = new Uri(Server.BaseAddress, "/mcp"),
            AdditionalHeaders = new Dictionary<string, string>
            {
                ["Authorization"] = "Bearer " + TestTokens.Create(audience, "test-user", role),
            },
        };

        var transport = new HttpClientTransport(
            transportOptions,
            handler is null ? CreateClient() : CreateDefaultClient(handler),
            ownsHttpClient: true);

        return await McpClient.CreateAsync(transport, options);
    }
}
