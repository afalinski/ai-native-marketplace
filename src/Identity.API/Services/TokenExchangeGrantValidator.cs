using System.Text.Json;
using System.Text.Json.Nodes;

namespace eShop.Identity.API.Services;

public class TokenExchangeGrantValidator : IExtensionGrantValidator
{
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    private readonly ITokenValidator _tokenValidator;
    private readonly ILogger<TokenExchangeGrantValidator> _logger;
    private readonly IReadOnlyDictionary<string, (string SourceAudience, string TargetScope)> _rules;

    public TokenExchangeGrantValidator(ITokenValidator tokenValidator, IConfiguration configuration,
        ILogger<TokenExchangeGrantValidator> logger)
    {
        _rules = TokenExchangeRules.For(configuration);
        _tokenValidator = tokenValidator;
        _logger = logger;
    }

    public string GrantType => Config.TokenExchangeGrantType;

    public async Task ValidateAsync(ExtensionGrantValidationContext context)
    {
        var request = context.Request;
        var callerId = request.Client?.ClientId;

        var subjectToken = request.Raw.Get("subject_token");
        if (string.IsNullOrEmpty(subjectToken))
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject_token is missing");
            return;
        }

        if (request.Raw.Get("subject_token_type") != AccessTokenType)
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject_token_type is not an access token");
            return;
        }

        var validation = await _tokenValidator.ValidateAccessTokenAsync(subjectToken);
        if (validation.IsError || validation.Claims is null)
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject token is not valid");
            return;
        }

        var claims = validation.Claims.ToList();

        var subject = claims.FirstOrDefault(c => c.Type == JwtClaimTypes.Subject)?.Value;
        if (string.IsNullOrEmpty(subject))
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject token has no sub claim");
            return;
        }

        if (callerId is null || !_rules.TryGetValue(callerId, out var rule))
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "client is not allowed to exchange tokens");
            return;
        }

        if (!claims.Any(c => c.Type == JwtClaimTypes.Audience && c.Value == rule.SourceAudience))
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject token audience does not match");
            return;
        }

        var scopes = request.RequestedScopes?.ToList() ?? [];
        if (scopes.Count != 1 || scopes[0] != rule.TargetScope)
        {
            Fail(context, TokenRequestErrors.InvalidScope, callerId, "requested scope is not the allowed target scope");
            return;
        }

        var act = new JsonObject { ["client_id"] = callerId };
        var previousActs = claims.Where(c => c.Type == JwtClaimTypes.Actor).ToList();
        if (previousActs.Count > 1)
        {
            Fail(context, TokenRequestErrors.InvalidGrant, callerId, "subject token has several act claims");
            return;
        }

        if (previousActs.Count == 1)
        {
            var previousAct = previousActs[0];
            JsonNode previous;
            try
            {
                previous = JsonNode.Parse(previousAct.Value);
            }
            catch (JsonException)
            {
                previous = null;
            }

            if (previous is not JsonObject)
            {
                Fail(context, TokenRequestErrors.InvalidGrant, callerId, "previous act claim is malformed");
                return;
            }

            act[JwtClaimTypes.Actor] = previous;
        }

        _logger.LogInformation("Token exchange granted to client {ClientId}", callerId);
        context.Result = new GrantValidationResult(
            subject: subject,
            authenticationMethod: GrantType,
            claims: [new Claim(JwtClaimTypes.Actor, act.ToJsonString(), IdentityServerConstants.ClaimValueTypes.Json)]);
    }

    private void Fail(ExtensionGrantValidationContext context, TokenRequestErrors error, string clientId, string reason)
    {
        _logger.LogWarning("Token exchange rejected for client {ClientId}: {Reason}", clientId, reason);
        context.Result = new GrantValidationResult(error);
    }
}
