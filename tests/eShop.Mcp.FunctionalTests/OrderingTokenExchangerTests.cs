#nullable enable
using System.Net;
using System.Net.Http;
using System.Threading;

using eShop.Mcp.Ordering;

namespace eShop.Mcp.FunctionalTests;

public sealed class OrderingTokenExchangerTests
{
    [Fact]
    public async Task Exchange_SendsTokenExchangeFields()
    {
        string? body = null;
        string? authorization = null;
        Uri? uri = null;
        var handler = new StubHandler(async request =>
        {
            uri = request.RequestUri;
            authorization = request.Headers.Authorization?.ToString();
            body = await request.Content!.ReadAsStringAsync();
            return Json(HttpStatusCode.OK, "{\"access_token\":\"exchanged\",\"expires_in\":300,\"token_type\":\"Bearer\"}");
        });

        var token = await CreateExchanger(handler).ExchangeAsync("subject-jwt", TestContext.Current.CancellationToken);

        Assert.Equal("exchanged", token);
        Assert.Equal("http://identity.test/connect/token", uri!.ToString());
        var form = System.Web.HttpUtility.ParseQueryString(body!);
        Assert.Equal("urn:ietf:params:oauth:grant-type:token-exchange", form["grant_type"]);
        Assert.Equal("subject-jwt", form["subject_token"]);
        Assert.Equal("urn:ietf:params:oauth:token-type:access_token", form["subject_token_type"]);
        Assert.Equal("orders", form["scope"]);
        // Client authentication: HTTP Basic with eshop-mcp and the configured secret.
        Assert.Equal("Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("eshop-mcp:secret")), authorization);
    }

    [Fact]
    public async Task Exchange_Failure_Throws()
    {
        var handler = new StubHandler(_ => Task.FromResult(Json(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}")));

        var ex = await Assert.ThrowsAsync<OrderingApiException>(
            () => CreateExchanger(handler).ExchangeAsync("subject-jwt", TestContext.Current.CancellationToken));

        Assert.Equal(400, ex.StatusCode);
        Assert.DoesNotContain("subject-jwt", ex.Message);
    }

    [Fact]
    public async Task Exchange_Unreachable_Throws()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("down"));

        await Assert.ThrowsAsync<OrderingApiException>(
            () => CreateExchanger(handler).ExchangeAsync("subject-jwt", TestContext.Current.CancellationToken));
    }

    private static OrderingTokenExchanger CreateExchanger(HttpMessageHandler handler)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Url"] = "http://identity.test",
            ["Identity:ClientSecret"] = "secret"
        }).Build();
        return new OrderingTokenExchanger(new HttpClient(handler), configuration);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;

        public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return _respond(request);
        }
    }
}
