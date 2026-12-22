#nullable enable

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using eShop.Assistant.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace eShop.Assistant.UnitTests.Identity;

[TestClass]
public class HostAuthenticationTests
{
    public TestContext TestContext { get; set; } = null!;

    private async Task<HttpStatusCode> GetInfo(string audience)
    {
        await using var factory = TestSigning.RealJwtFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/info");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestSigning.Token(audience));
        using var response = await client.SendAsync(request, TestContext.CancellationToken);
        return response.StatusCode;
    }

    [TestMethod]
    public async Task Host_RejectsTokenWithOtherAudience() =>
        Assert.AreEqual(HttpStatusCode.Unauthorized, await GetInfo("eshop-mcp"));

    [TestMethod]
    public async Task Host_AcceptsTokenWithAssistantAudience() =>
        Assert.AreEqual(HttpStatusCode.OK, await GetInfo("assistant"));

    [TestMethod]
    public void Host_WithoutIdentityUrl_FailsToStart()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseEnvironment("Development").UseSetting("Identity:Url", " "));

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Identity:Url", ex.ToString());
    }

    // Plain HTTP metadata is for local runs only: Development, or an authority on this machine.
    [TestMethod]
    [DataRow("Development", "http://identity.test", false)]
    [DataRow("Production", "http://localhost:5223", false)]
    [DataRow("Production", "https://identity.test", true)]
    public void Host_RequiresHttpsMetadata_OutsideLocalRuns(string environment, string identityUrl, bool expected)
    {
        using var factory = WithModelKey(environment, identityUrl);

        var options = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.AreEqual(expected, options.RequireHttpsMetadata);
    }

    [TestMethod]
    public void Host_OutsideDevelopment_RefusesPlainHttpIdentityElsewhere()
    {
        using var factory = WithModelKey("Production", "http://identity.test");
        var monitor = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();

        Assert.ThrowsExactly<InvalidOperationException>(() => monitor.Get(JwtBearerDefaults.AuthenticationScheme));
    }

    // Outside Development the host starts only with a model key. No call is made with this one.
    private static WebApplicationFactory<Program> WithModelKey(string environment, string identityUrl) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment(environment)
            .UseSetting("Identity:Url", identityUrl)
            .UseSetting("Assistant:AnthropicApiKey", "test-key"));

    [TestMethod]
    public async Task Host_WithMcpUrl_UsesScopedMcpToolSource()
    {
        await using var factory = TestSigning.RealJwtFactory()
            .WithWebHostBuilder(b => b.UseSetting("Mcp:Url", "http://mcp.test"));

        await using var scope = factory.Services.CreateAsyncScope();
        var source = scope.ServiceProvider.GetRequiredService<IToolSource>();

        Assert.IsInstanceOfType<McpToolSource>(source);
    }
}
