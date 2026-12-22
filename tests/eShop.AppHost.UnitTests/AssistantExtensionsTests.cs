using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;
using eShop.AppHost;

namespace eShop.AppHost.UnitTests;

[TestClass]
public class AssistantExtensionsTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void AddAssistant_AddsResources()
    {
        var (builder, _, _, assistant, ui) = AddAssistant();

        CollectionAssert.IsSubsetOf(
            new[] { "eshop-assistant", "assistant-ui", "assistant-client-secret", "assistant-ui-port" },
            builder.Resources.Select(resource => resource.Name).ToArray());
        Assert.IsTrue(builder.Resources.OfType<ParameterResource>().Single(p => p.Name == "assistant-client-secret").Secret);

        var assistantEndpoint = assistant.Resource.Annotations.OfType<EndpointAnnotation>().Single();
        Assert.AreEqual("http", assistantEndpoint.Name);
        Assert.AreEqual(5240, assistantEndpoint.Port);

        var uiEndpoint = ui.Resource.Annotations.OfType<EndpointAnnotation>().Single();
        Assert.AreEqual("http", uiEndpoint.Name);
        Assert.AreEqual(5174, uiEndpoint.Port);

        CollectionAssert.IsSubsetOf(
            new[] { "identity-api", "eshop-mcp" },
            assistant.Resource.Annotations.OfType<WaitAnnotation>().Select(wait => wait.Resource.Name).ToArray());

        // "npm install" rewrites package-lock.json and fails on this dependency tree.
        var install = ui.Resource.Annotations.OfType<JavaScriptInstallCommandAnnotation>().Last();
        Assert.AreEqual("ci", install.Args.First());
    }

    [TestMethod]
    public async Task AddAssistant_WiresIdentityClientUrlAndSecret()
    {
        var (builder, identity, identityAnnotations, assistant, ui) = AddAssistant();
        var secret = builder.Resources.Single(resource => resource.Name == "assistant-client-secret");

        var identityEnv = await GetEnvironment(builder, identity.Resource, identityAnnotations);
        Assert.AreEqual("http://localhost:5174", identityEnv["AssistantUiClient"]);
        Assert.AreSame(secret, identityEnv["AssistantClientSecret"]);

        var assistantEnv = await GetEnvironment(builder, assistant.Resource);
        Assert.AreSame(secret, assistantEnv["Identity__ClientSecret"]);
        Assert.AreEqual("http://localhost:5174", assistantEnv["AssistantUi__Origin"]);
        Assert.AreEqual("Development", assistantEnv["ASPNETCORE_ENVIRONMENT"]);
        AssertEndpoint(assistantEnv["Identity__Url"], "identity-api");
        AssertEndpoint(assistantEnv["Mcp__Url"], "eshop-mcp");

        var uiEnv = await GetEnvironment(builder, ui.Resource);
        AssertEndpoint(uiEnv["VITE_IDENTITY_URL"], "identity-api");
        AssertEndpoint(uiEnv["VITE_ASSISTANT_URL"], "eshop-assistant");
    }

    [TestMethod]
    public async Task AddAssistant_PortParameter_MovesUiAndOrigin()
    {
        var (builder, identity, identityAnnotations, assistant, ui) = AddAssistant(uiPort: "6001");

        Assert.AreEqual(6001, ui.Resource.Annotations.OfType<EndpointAnnotation>().Single().Port);
        Assert.AreEqual("http://localhost:6001", (await GetEnvironment(builder, identity.Resource, identityAnnotations))["AssistantUiClient"]);
        Assert.AreEqual("http://localhost:6001", (await GetEnvironment(builder, assistant.Resource))["AssistantUi__Origin"]);
    }

    [TestMethod]
    public async Task AddAssistant_NoKey_NoKeyVariable()
    {
        var (builder, _, _, assistant, _) = AddAssistant();

        var env = await GetEnvironment(builder, assistant.Resource);

        Assert.IsFalse(env.ContainsKey("Assistant__AnthropicApiKey"));
        Assert.IsFalse(builder.Resources.Any(resource => resource.Name == "anthropic-api-key"));
    }

    [TestMethod]
    public async Task AddAssistant_WithKey_SetsKeyVariable()
    {
        var (builder, _, _, assistant, _) = AddAssistant(apiKey: "test-key");

        var env = await GetEnvironment(builder, assistant.Resource);

        var parameter = builder.Resources.OfType<ParameterResource>().Single(p => p.Name == "anthropic-api-key");
        Assert.IsTrue(parameter.Secret);
        Assert.AreSame(parameter, env["Assistant__AnthropicApiKey"]);
        // Only the scripted mode needs Development, and with a key there is no scripted mode.
        Assert.IsFalse(env.ContainsKey("ASPNETCORE_ENVIRONMENT"));
    }

    [TestMethod]
    public async Task AddClaudeCodeClient_RunMode_SetsIdentityFlag()
    {
        var (builder, identity, identityAnnotations, _, _) = AddAssistant();

        builder.AddClaudeCodeClient(identity);

        var env = await GetEnvironment(builder, identity.Resource, identityAnnotations);
        Assert.AreEqual("true", env["ClaudeCodeClient"]);
    }

    [TestMethod]
    public async Task AddClaudeCodeClient_PublishMode_SetsNothing()
    {
        var (builder, identity, identityAnnotations, _, _) = AddAssistant(args: ["--publisher", "manifest"]);
        Assert.IsTrue(builder.ExecutionContext.IsPublishMode);

        builder.AddClaudeCodeClient(identity);

        var env = await GetEnvironment(builder, identity.Resource, identityAnnotations);
        Assert.IsFalse(env.ContainsKey("ClaudeCodeClient"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AddMcpResourceUrl_GivesIdentityServerAndHostTheSameUrl(bool publish)
    {
        var (builder, identity, identityAnnotations, assistant, _) = AddAssistant(args: publish ? ["--publisher", "manifest"] : null);
        var assistantAnnotations = assistant.Resource.Annotations.Count;
        var mcp = builder.CreateResourceBuilder(builder.Resources.OfType<DotnetProjectResource>().Single(r => r.Name == "eshop-mcp"));
        var mcpAnnotations = mcp.Resource.Annotations.Count;

        builder.AddMcpResourceUrl(identity, mcp, assistant);

        var url = Assert.IsInstanceOfType<ReferenceExpression>(
            (await GetEnvironment(builder, identity.Resource, identityAnnotations))["McpResourceUrl"]);
        Assert.AreEqual("{0}/mcp", url.Format);
        AssertEndpoint(url.ValueProviders.Single(), "eshop-mcp");
        Assert.AreSame(url, (await GetEnvironment(builder, mcp.Resource, mcpAnnotations))["Mcp__ResourceUrl"]);
        Assert.AreSame(url, (await GetEnvironment(builder, assistant.Resource, assistantAnnotations))["Mcp__ResourceUrl"]);
    }

    private static (
        IDistributedApplicationBuilder Builder,
        IResourceBuilder<DotnetProjectResource> Identity,
        int IdentityAnnotations,
        IResourceBuilder<DotnetProjectResource> Assistant,
        IResourceBuilder<ViteAppResource> Ui) AddAssistant(string apiKey = "", string? uiPort = null, string[]? args = null)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            AssemblyName = typeof(AssistantExtensionsTests).Assembly.FullName,
            ProjectDirectory = Path.Combine(FindRepositoryRoot(), "src", "eShop.AppHost"),
            DisableDashboard = true,
            Args = args ?? []
        });
        // Set both values, so that the machine's environment does not leak into the test.
        builder.Configuration["Parameters:anthropic-api-key"] = apiKey;
        builder.Configuration["Parameters:assistant-ui-port"] = uiPort;

        var identity = builder.AddDotnetProject("identity-api", "../Identity.API", o => o.ExcludeLaunchProfile = true)
            .WithHttpEndpoint();
        var mcp = builder.AddDotnetProject("eshop-mcp", "../eShop.Mcp", o => o.ExcludeLaunchProfile = true)
            .WithHttpEndpoint();
        var identityAnnotations = identity.Resource.Annotations.Count;

        var (assistant, ui) = builder.AddAssistant(identity, identity.GetEndpoint("http"), mcp);

        return (builder, identity, identityAnnotations, assistant, ui);
    }

    // Runs the environment callbacks and returns the values unresolved: nothing is allocated without a running app.
    private async Task<Dictionary<string, object>> GetEnvironment(
        IDistributedApplicationBuilder builder, IResource resource, int skip = 0)
    {
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, resource, cancellationToken: TestContext.CancellationToken);
        foreach (var annotation in resource.Annotations.Skip(skip).OfType<EnvironmentCallbackAnnotation>().ToArray())
        {
            await annotation.Callback(context);
        }

        return context.EnvironmentVariables;
    }

    private static void AssertEndpoint(object value, string resourceName)
    {
        var endpoint = Assert.IsInstanceOfType<EndpointReference>(value);
        Assert.AreEqual(resourceName, endpoint.Resource.Name);
        Assert.AreEqual("http", endpoint.EndpointName);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "eShop.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new DirectoryNotFoundException("Could not locate the eShop repository root.");
    }
}
