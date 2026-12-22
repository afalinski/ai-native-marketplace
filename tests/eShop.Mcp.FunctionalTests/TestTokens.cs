#nullable enable
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;

using Microsoft.IdentityModel.Tokens;

namespace eShop.Mcp.FunctionalTests;

public static class TestTokens
{
    public const string Issuer = "https://identity.test";

    // The canonical URL of the server under test, and so the audience of its tokens.
    public const string ResourceUrl = "http://localhost/mcp";

    public static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    public const string ClientId = "test-client";

    public static string Create(string audience, string sub, string? role)
    {
        var claims = new List<Claim> { new("sub", sub), new("client_id", ClientId) };
        if (role is not null)
        {
            claims.Add(new Claim("role", role));
        }

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
