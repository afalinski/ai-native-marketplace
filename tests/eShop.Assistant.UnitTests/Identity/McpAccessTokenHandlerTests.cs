#nullable enable

using System.Linq;
using System.Net;
using System.Net.Http;
using eShop.Assistant.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Identity;

[TestClass]
public class McpAccessTokenHandlerTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class FakeExchanger(FakeTimeProvider clock)
        : McpTokenExchanger(new HttpClient(), new ConfigurationBuilder().Build(), clock)
    {
        public int Calls { get; private set; }

        public override Task<(string Token, DateTimeOffset ExpiresAt)> ExchangeAsync(string subjectToken, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(($"exchanged-{Calls}-{subjectToken}", clock.GetUtcNow().AddSeconds(300)));
        }
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public List<string?> Bearers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bearers.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static UserTokenAccessor Accessor(string? bearer)
    {
        var context = new DefaultHttpContext();
        if (bearer is not null)
        {
            context.Request.Headers.Authorization = "Bearer " + bearer;
        }

        return new UserTokenAccessor(new HttpContextAccessor { HttpContext = context });
    }

    private static (HttpClient Client, FakeExchanger Exchanger, Recorder Recorder, FakeTimeProvider Time) Create(string? bearer = "user-token")
    {
        var time = new FakeTimeProvider();
        var exchanger = new FakeExchanger(time);
        var recorder = new Recorder();
        var handler = new McpAccessTokenHandler(exchanger, Accessor(bearer), time) { InnerHandler = recorder };
        return (new HttpClient(handler), exchanger, recorder, time);
    }

    [TestMethod]
    public async Task Handler_AddsBearer()
    {
        var (client, _, recorder, _) = Create();

        await client.GetAsync("http://mcp/mcp", TestContext.CancellationToken);

        Assert.AreEqual("Bearer exchanged-1-user-token", recorder.Bearers.Single());
    }

    [TestMethod]
    public async Task Handler_CachesWithinLifetime()
    {
        var (client, exchanger, recorder, time) = Create();

        await client.GetAsync("http://mcp/mcp", TestContext.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(239));
        await client.GetAsync("http://mcp/mcp", TestContext.CancellationToken);

        Assert.AreEqual(1, exchanger.Calls);
        Assert.AreEqual(recorder.Bearers[0], recorder.Bearers[1]);
    }

    [TestMethod]
    public async Task TokenNearExpiry_ExchangesAgain()
    {
        var (client, exchanger, recorder, time) = Create();

        await client.GetAsync("http://mcp/mcp", TestContext.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(241));
        await client.GetAsync("http://mcp/mcp", TestContext.CancellationToken);

        Assert.AreEqual(2, exchanger.Calls);
        Assert.AreEqual("Bearer exchanged-2-user-token", recorder.Bearers[1]);
    }

    [TestMethod]
    public async Task NoUserToken_FailsWithoutExchangeOrCall()
    {
        var (client, exchanger, recorder, _) = Create(bearer: null);

        await Assert.ThrowsAsync<McpTokenExchangeException>(
            () => client.GetAsync("http://mcp/mcp", TestContext.CancellationToken));

        Assert.AreEqual(0, exchanger.Calls);
        Assert.IsEmpty(recorder.Bearers);
    }
}
