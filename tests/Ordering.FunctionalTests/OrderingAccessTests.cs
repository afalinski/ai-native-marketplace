using System.Net;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Asp.Versioning.Http;
using eShop.Ordering.API.Application.Models;

namespace eShop.Ordering.FunctionalTests;

// Who may call Ordering, and whose orders they may cancel. A class of its own, so the orders created here
// do not show up in the database that OrderingApiTests expects to be empty.
// One collection: each fixture starts its own Identity.API, and two of them cannot run at the same time.
[Collection("Ordering")]
public sealed class OrderingAccessTests : IClassFixture<OrderingApiFixture>
{
    private readonly HttpClient _httpClient;

    public OrderingAccessTests(OrderingApiFixture fixture)
    {
        var handler = new ApiVersionHandler(new QueryStringApiVersionWriter(), new ApiVersion(1.0));
        _httpClient = fixture.CreateDefaultClient(handler);
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("http://localhost:5230/mcp")]
    public async Task TokenForAnotherAudience_401_OnNonCancelRoutes(string audience)
    {
        var get = new HttpRequestMessage(HttpMethod.Get, "api/orders");
        var ship = new HttpRequestMessage(HttpMethod.Put, "api/orders/ship")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = "-1" }), UTF8Encoding.UTF8, "application/json")
        };
        ship.Headers.Add("x-requestid", Guid.NewGuid().ToString());

        foreach (var request in new[] { get, ship })
        {
            request.Headers.Authorization = new("Bearer", TestTokens.Create([audience]));
            var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    // The web app asks for both scopes, so its token has two audiences.
    [Theory]
    [InlineData("orders")]
    [InlineData("orders", "basket")]
    public async Task TokenForOrders_200(params string[] audiences)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "api/orders");
        request.Headers.Authorization = new("Bearer", TestTokens.Create(audiences));

        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cancel_ByOwner_CancelsTheOrder()
    {
        var owner = Guid.NewGuid().ToString();
        var orderNumber = await CreateOrderForAsync(owner);

        var response = await CancelAsync(orderNumber, owner);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfAsync(orderNumber));
    }

    [Fact]
    public async Task Cancel_ByAnotherShopper_403_AndTheOrderIsUnchanged()
    {
        var orderNumber = await CreateOrderForAsync(Guid.NewGuid().ToString());

        var response = await CancelAsync(orderNumber, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Submitted", await StatusOfAsync(orderNumber));
    }

    // "x-test-delegated: support" adds the act claim and the support role, as the MCP server's token has.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_BySupport_CancelsAnyOrder(bool delegated)
    {
        var orderNumber = await CreateOrderForAsync(Guid.NewGuid().ToString());
        var supportHeader = delegated ? ("x-test-delegated", "support") : ("x-test-role", "support");

        var response = await CancelAsync(orderNumber, Guid.NewGuid().ToString(), supportHeader);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfAsync(orderNumber));
    }

    // Signed tokens: the "sub" and "role" claims go through the claim mapping of the real handler.
    [Theory]
    [InlineData(null)]
    [InlineData("support")]
    public async Task Cancel_WithSignedToken_ByOwnerOrSupport_CancelsTheOrder(string role)
    {
        var owner = Guid.NewGuid().ToString();
        var orderNumber = await CreateOrderForAsync(owner);
        var caller = role is null ? owner : Guid.NewGuid().ToString();
        var request = new HttpRequestMessage(HttpMethod.Put, "api/orders/cancel")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = orderNumber }), UTF8Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-requestid", Guid.NewGuid().ToString());
        request.Headers.Authorization = new("Bearer", TestTokens.Create(["orders"], caller, role));

        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await StatusOfAsync(orderNumber));
    }

    // The MCP server only cancels, so its delegated token cannot ship, not even for support.
    [Theory]
    [InlineData("plain")]
    [InlineData("support")]
    public async Task DelegatedShip_403(string delegated)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "api/orders/ship")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = "-1" }), UTF8Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-requestid", Guid.NewGuid().ToString());
        request.Headers.Add("x-test-delegated", delegated);

        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<int> CreateOrderForAsync(string userId)
    {
        var item = new BasketItem { Id = "1", ProductId = 12, ProductName = "Test", UnitPrice = 10, Quantity = 1 };
        var order = new CreateOrderRequest(userId, "TestUser", "city", "street", "state", "country", "zip",
            "4111111111111111", "Test User", DateTime.UtcNow.AddYears(1), "123", 1, userId, new List<BasketItem> { item });
        var request = new HttpRequestMessage(HttpMethod.Post, "api/orders")
        {
            Content = new StringContent(JsonSerializer.Serialize(order), UTF8Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-requestid", Guid.NewGuid().ToString());
        (await _httpClient.SendAsync(request, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // POST answers 200 even on failure, so read the order back as its buyer.
        var list = new HttpRequestMessage(HttpMethod.Get, "api/orders");
        list.Headers.Add("x-test-sub", userId);
        var response = await _httpClient.SendAsync(list, TestContext.Current.CancellationToken);
        var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return Assert.Single(orders.RootElement.EnumerateArray()).GetProperty("orderNumber").GetInt32();
    }

    private Task<HttpResponseMessage> CancelAsync(int orderNumber, string sub, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "api/orders/cancel")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = orderNumber }), UTF8Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-requestid", Guid.NewGuid().ToString());
        request.Headers.Add("x-test-sub", sub);
        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return _httpClient.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<string> StatusOfAsync(int orderNumber)
    {
        var json = await _httpClient.GetStringAsync($"api/orders/{orderNumber}", TestContext.Current.CancellationToken);
        return JsonDocument.Parse(json).RootElement.GetProperty("status").GetString();
    }
}
