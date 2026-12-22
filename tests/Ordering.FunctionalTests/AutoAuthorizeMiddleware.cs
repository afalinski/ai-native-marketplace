namespace eShop.Ordering.FunctionalTests;

class AutoAuthorizeMiddleware
{
    public const string IDENTITY_ID = "9e3163b9-1ae6-4652-9dc6-7898ab7b7a00";

    private readonly RequestDelegate _next;

    public AutoAuthorizeMiddleware(RequestDelegate rd)
    {
        _next = rd;
    }

    public async Task Invoke(HttpContext httpContext)
    {
        var identity = new ClaimsIdentity("cookies");

        identity.AddClaim(new Claim("sub", IDENTITY_ID));
        identity.AddClaim(new Claim("unique_name", IDENTITY_ID));
        identity.AddClaim(new Claim(ClaimTypes.Name, IDENTITY_ID));
        // A token issued for Ordering, unless the test asks for another audience.
        identity.AddClaim(new Claim("aud", httpContext.Request.Headers.TryGetValue("x-test-audience", out var audience)
            ? audience.ToString()
            : "orders"));

        if (httpContext.Request.Headers.TryGetValue("x-test-delegated", out var delegated))
        {
            identity.AddClaim(new Claim("act", "{\"client_id\":\"eshop-mcp\"}"));
            if (delegated.ToString().Contains("support"))
            {
                identity.AddClaim(new Claim("role", "support"));
            }
        }

        // Replace the principal: AddIdentity keeps the anonymous identity first, so User.Identity.IsAuthenticated
        // is false and PolicyEvaluator turns a failed policy into a Challenge (401) instead of a Forbid (403).
        httpContext.User = new ClaimsPrincipal(identity);

        await _next.Invoke(httpContext);
    }
}
