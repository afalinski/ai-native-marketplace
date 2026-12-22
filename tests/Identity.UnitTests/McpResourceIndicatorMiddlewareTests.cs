using eShop.Identity.API.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace eShop.Identity.UnitTests;

[TestClass]
public class McpResourceIndicatorMiddlewareTests
{
    private const string McpUrl = "http://localhost:5230/mcp";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("claude-code", McpUrl, false)]
    [DataRow("claude-code", "http://localhost:9999/mcp", true)]
    [DataRow("webapp", McpUrl, true)]
    public async Task Authorize_DropsOnlyOurResource(string clientId, string resource, bool kept)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/connect/authorize";
        context.Request.QueryString = QueryString.Create(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["resource"] = resource,
            ["scope"] = "eshop-mcp offline_access"
        });

        await Invoke(context);

        Assert.AreEqual(kept, context.Request.Query.ContainsKey("resource"));
        Assert.AreEqual("eshop-mcp offline_access", context.Request.Query["scope"].ToString());
        Assert.AreEqual(clientId, context.Request.Query["client_id"].ToString());
    }

    [TestMethod]
    [DataRow("claude-code", McpUrl, false)]
    [DataRow("claude-code", "http://localhost:9999/mcp", true)]
    [DataRow("webapp", McpUrl, true)]
    public async Task Token_DropsOnlyOurResource(string clientId, string resource, bool kept)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/connect/token";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["client_id"] = clientId,
            ["resource"] = resource,
            ["grant_type"] = "refresh_token"
        });

        await Invoke(context);

        var form = await context.Request.ReadFormAsync(TestContext.CancellationToken);
        Assert.AreEqual(kept, form.ContainsKey("resource"));
        Assert.AreEqual("refresh_token", form["grant_type"].ToString());
    }

    private static async Task Invoke(HttpContext context)
    {
        var called = false;
        var middleware = new McpResourceIndicatorMiddleware(_ => { called = true; return Task.CompletedTask; }, McpUrl);

        await middleware.InvokeAsync(context);

        Assert.IsTrue(called);
    }
}
