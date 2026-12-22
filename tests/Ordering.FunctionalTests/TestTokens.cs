using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace eShop.Ordering.FunctionalTests;

// Signed tokens of a test issuer, so that the audience check of the real JwtBearer handler can be exercised.
static class TestTokens
{
    private const string Issuer = "http://test-issuer";

    private static readonly RsaSecurityKey s_key = new(RSA.Create(2048));

    public static void TrustTestKey(JwtBearerOptions options)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
        configuration.SigningKeys.Add(s_key);
        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        options.TokenValidationParameters.ValidIssuers = [Issuer];
    }

    public static string Create(string[] audiences, string sub = null, string role = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = sub ?? Guid.NewGuid().ToString(),
            ["aud"] = audiences.Length == 1 ? audiences[0] : audiences
        };
        if (role is not null)
        {
            claims["role"] = role;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(s_key, SecurityAlgorithms.RsaSha256)
        });
    }
}
