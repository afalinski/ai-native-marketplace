#nullable enable

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using eShop.Assistant.Tools;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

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
