namespace eShop.Assistant.Identity;

/// <summary>The raw bearer token of the current request, or null when there is none.</summary>
public sealed class UserTokenAccessor(IHttpContextAccessor httpContext)
{
    private const string Prefix = "Bearer ";

    public string? Current
    {
        get
        {
            var header = httpContext.HttpContext?.Request.Headers.Authorization.ToString();
            if (header is null || !header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var token = header[Prefix.Length..].Trim();
            return token.Length == 0 ? null : token;
        }
    }
}
