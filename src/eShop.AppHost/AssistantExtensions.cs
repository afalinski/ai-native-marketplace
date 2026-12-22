using System.Globalization;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;

namespace eShop.AppHost;

public static class AssistantExtensions
{
    private const int HostPort = 5240;
    private const int DefaultUiPort = 5174;

    /// <summary>
    /// Adds the assistant host and its SPA, and registers both of them in Identity.
    /// </summary>
    public static (IResourceBuilder<DotnetProjectResource> Assistant, IResourceBuilder<ViteAppResource> Ui) AddAssistant(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<DotnetProjectResource> identityApi,
        EndpointReference identityEndpoint,
        IResourceBuilder<DotnetProjectResource> mcp)
    {
        var clientSecret = builder.AddParameter("assistant-client-secret", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);

        // Identity and the host compare the exact UI origin, so the port must be known while the model is built.
        var uiPort = int.TryParse(builder.Configuration["Parameters:assistant-ui-port"], CultureInfo.InvariantCulture, out var port)
            ? port
            : DefaultUiPort;
        builder.AddParameter("assistant-ui-port", uiPort.ToString(CultureInfo.InvariantCulture));
        var uiOrigin = string.Create(CultureInfo.InvariantCulture, $"http://localhost:{uiPort}");

        // No launch profile: the endpoint and the environment are set here.
        var assistant = builder.AddDotnetProject("eshop-assistant", "../eShop.Assistant", o => o.ExcludeLaunchProfile = true)
            .WithHttpEndpoint(port: HostPort)
            .WithEnvironment("Identity__Url", identityEndpoint)
            .WithEnvironment("Identity__ClientSecret", clientSecret)
            .WithEnvironment("Mcp__Url", mcp.GetEndpoint("http"))
            .WithEnvironment("AssistantUi__Origin", uiOrigin)
            .WaitFor(identityApi)
            .WaitFor(mcp);

        // The parameter exists only when a key is configured, so that a start without a key does not prompt for one.
        if (!string.IsNullOrEmpty(builder.Configuration["Parameters:anthropic-api-key"]))
        {
            assistant.WithEnvironment("Assistant__AnthropicApiKey", builder.AddParameter("anthropic-api-key", secret: true));
        }
        else if (builder.ExecutionContext.IsRunMode)
        {
            // Without a model key the host has only its scripted mode, which needs the Development environment.
            assistant.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
        }

        // AddViteApp already has an "http" endpoint, so pin its port instead of adding a second one.
        // "npm ci" keeps package-lock.json as it is.
        var ui = builder.AddViteApp("assistant-ui", "../eShop.Assistant.UI")
            .WithNpm(installCommand: "ci")
            .WithEndpoint("http", endpoint => endpoint.Port = uiPort)
            .WithEnvironment("VITE_IDENTITY_URL", identityEndpoint)
            .WithEnvironment("VITE_ASSISTANT_URL", assistant.GetEndpoint("http"));

        identityApi.WithEnvironment("AssistantUiClient", uiOrigin)
            .WithEnvironment("AssistantClientSecret", clientSecret);

        return (assistant, ui);
    }

    /// <summary>
    /// Gives Identity, the MCP server and the assistant host the same canonical URL of the server (RFC 8707).
    /// Identity names the API resource after it; the server requires it as the token audience and publishes it in
    /// its resource metadata; the assistant host sends it as "resource" in its token exchange.
    /// It is the URL in .mcp.json. Needed in every mode, because the assistant exchanges tokens for it.
    /// </summary>
    public static void AddMcpResourceUrl(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<DotnetProjectResource> identityApi,
        IResourceBuilder<DotnetProjectResource> mcp,
        IResourceBuilder<DotnetProjectResource> assistant)
    {
        var url = ReferenceExpression.Create($"{mcp.GetEndpoint("http")}/mcp");
        identityApi.WithEnvironment("McpResourceUrl", url);
        mcp.WithEnvironment("Mcp__ResourceUrl", url);
        assistant.WithEnvironment("Mcp__ResourceUrl", url);
    }

    /// <summary>
    /// Registers Claude Code in Identity, so that it can sign in to the MCP server. Run mode only.
    /// </summary>
    public static void AddClaudeCodeClient(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<DotnetProjectResource> identityApi)
    {
        if (!builder.ExecutionContext.IsRunMode)
        {
            return;
        }

        identityApi.WithEnvironment("ClaudeCodeClient", "true");
    }
}
