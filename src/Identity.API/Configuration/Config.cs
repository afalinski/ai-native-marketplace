namespace eShop.Identity.API.Configuration
{
    public class Config
    {
        // RFC 8693 token exchange grant type, shared with the exchange validator.
        public const string TokenExchangeGrantType = "urn:ietf:params:oauth:grant-type:token-exchange";

        public const string ClaudeCodeClientId = "claude-code";

        // The role that may act on orders. eShop.Mcp, Ordering.API and the assistant host check the same value.
        public const string SupportRole = "support";

        // The scope of the MCP server. The resource behind it is named by the server's canonical URL, see below.
        public const string McpScope = "eshop-mcp";

        // The canonical URL of eShop.Mcp, for example http://localhost:5230/mcp. Null when it is not configured:
        // then neither the MCP resource nor its scope exists. A logical name would give tokens that are not
        // bound to the server (RFC 8707).
        public static string GetMcpResourceUrl(IConfiguration configuration)
        {
            var url = configuration["McpResourceUrl"];
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException("McpResourceUrl is not an absolute http or https URL.");
            }

            return url;
        }

        // ApiResources define the apis in your system
        public static IEnumerable<ApiResource> GetApis(IConfiguration configuration)
        {
            var apis = new List<ApiResource>
            {
                new ApiResource("orders", "Orders Service") { Scopes = { "orders" }, UserClaims = { JwtClaimTypes.Role } },
                new ApiResource("basket", "Basket Service") { Scopes = { "basket" } },
                new ApiResource("webhooks", "Webhooks registration Service") { Scopes = { "webhooks" } },
                new ApiResource("assistant", "eShop Assistant") { Scopes = { "assistant" }, UserClaims = { JwtClaimTypes.Role } },
            };

            // An MCP client sends the server URL as "resource", and the URL becomes the "aud" of its token.
            if (GetMcpResourceUrl(configuration) is { } mcpUrl)
            {
                apis.Add(new ApiResource(mcpUrl, "eShop MCP Server") { Scopes = { McpScope }, UserClaims = { JwtClaimTypes.Role } });
            }

            return apis;
        }

        // ApiScope is used to protect the API 
        //The effect is the same as that of API resources in IdentityServer 3.x
        public static IEnumerable<ApiScope> GetApiScopes(IConfiguration configuration)
        {
            var scopes = new List<ApiScope>
            {
                new ApiScope("orders", "Orders Service"),
                new ApiScope("basket", "Basket Service"),
                new ApiScope("webhooks", "Webhooks registration Service"),
                new ApiScope("assistant", "eShop Assistant"),
            };

            if (GetMcpResourceUrl(configuration) is not null)
            {
                scopes.Add(new ApiScope(McpScope, "eShop MCP Server"));
            }

            return scopes;
        }

        // Identity resources are data like user ID, name, or email address of a user
        // see: http://docs.identityserver.io/en/release/configuration/resources.html
        public static IEnumerable<IdentityResource> GetResources()
        {
            return new List<IdentityResource>
            {
                new IdentityResources.OpenId(),
                new IdentityResources.Profile()
            };
        }

        // client want to access resources (aka scopes)
        public static IEnumerable<Client> GetClients(IConfiguration configuration)
        {
            var clients = new List<Client>
            {
                new Client
                {
                    ClientId = "maui",
                    ClientName = "eShop MAUI OpenId Client",
                    AllowedGrantTypes = GrantTypes.Code,                    
                    //Used to retrieve the access token on the back channel.
                    ClientSecrets =
                    {
                        new Secret("secret".Sha256())
                    },
                    RedirectUris = { configuration["MauiCallback"] },
                    RequireConsent = false,
                    RequirePkce = true,
                    PostLogoutRedirectUris = { $"{configuration["MauiCallback"]}/Account/Redirecting" },
                    //AllowedCorsOrigins = { "http://eshopxamarin" },
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        IdentityServerConstants.StandardScopes.OfflineAccess,
                        "orders",
                        "basket",
                        "mobileshoppingagg",
                        "webhooks"
                    },
                    //Allow requesting refresh tokens for long lived API access
                    AllowOfflineAccess = true,
                    AllowAccessTokensViaBrowser = true,
                    AlwaysIncludeUserClaimsInIdToken = true,
                    AccessTokenLifetime = 60*60*2, // 2 hours
                    IdentityTokenLifetime= 60*60*2 // 2 hours
                },
                new Client
                {
                    ClientId = "webapp",
                    ClientName = "WebApp Client",
                    ClientSecrets = new List<Secret>
                    {
                        new Secret("secret".Sha256())
                    },
                    ClientUri = $"{configuration["WebAppClient"]}",                             // public uri of the client
                    AllowedGrantTypes = GrantTypes.Code,
                    AllowAccessTokensViaBrowser = false,
                    RequireConsent = false,
                    AllowOfflineAccess = true,
                    AlwaysIncludeUserClaimsInIdToken = true,
                    RequirePkce = false,
                    RedirectUris = new List<string>
                    {
                        $"{configuration["WebAppClient"]}/signin-oidc"
                    },
                    PostLogoutRedirectUris = new List<string>
                    {
                        $"{configuration["WebAppClient"]}/signout-callback-oidc"
                    },
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        IdentityServerConstants.StandardScopes.OfflineAccess,
                        "orders",
                        "basket",
                        "webshoppingagg",
                        "webhooks"
                    },
                    AccessTokenLifetime = 60*60*2, // 2 hours
                    IdentityTokenLifetime= 60*60*2 // 2 hours
                },
                new Client
                {
                    ClientId = "webhooksclient",
                    ClientName = "Webhooks Client",
                    ClientSecrets = new List<Secret>
                    {
                        new Secret("secret".Sha256())
                    },
                    ClientUri = $"{configuration["WebhooksWebClient"]}",                             // public uri of the client
                    AllowedGrantTypes = GrantTypes.Code,
                    AllowAccessTokensViaBrowser = false,
                    RequireConsent = false,
                    AllowOfflineAccess = true,
                    AlwaysIncludeUserClaimsInIdToken = true,
                    RedirectUris = new List<string>
                    {
                        $"{configuration["WebhooksWebClient"]}/signin-oidc"
                    },
                    PostLogoutRedirectUris = new List<string>
                    {
                        $"{configuration["WebhooksWebClient"]}/signout-callback-oidc"
                    },
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        IdentityServerConstants.StandardScopes.OfflineAccess,
                        "webhooks"
                    },
                    AccessTokenLifetime = 60*60*2, // 2 hours
                    IdentityTokenLifetime= 60*60*2 // 2 hours
                },
                new Client
                {
                    ClientId = "basketswaggerui",
                    ClientName = "Basket Swagger UI",
                    AllowedGrantTypes = GrantTypes.Implicit,
                    AllowAccessTokensViaBrowser = true,

                    RedirectUris = { $"{configuration["BasketApiClient"]}/swagger/oauth2-redirect.html" },
                    PostLogoutRedirectUris = { $"{configuration["BasketApiClient"]}/swagger/" },

                    AllowedScopes =
                    {
                        "basket"
                    }
                },
                new Client
                {
                    ClientId = "orderingswaggerui",
                    ClientName = "Ordering Swagger UI",
                    AllowedGrantTypes = GrantTypes.Implicit,
                    AllowAccessTokensViaBrowser = true,

                    RedirectUris = { $"{configuration["OrderingApiClient"]}/swagger/oauth2-redirect.html" },
                    PostLogoutRedirectUris = { $"{configuration["OrderingApiClient"]}/swagger/" },

                    AllowedScopes =
                    {
                        "orders"
                    }
                },
                new Client
                {
                    ClientId = "webhooksswaggerui",
                    ClientName = "WebHooks Service Swagger UI",
                    AllowedGrantTypes = GrantTypes.Implicit,
                    AllowAccessTokensViaBrowser = true,

                    RedirectUris = { $"{configuration["WebhooksApiClient"]}/swagger/oauth2-redirect.html" },
                    PostLogoutRedirectUris = { $"{configuration["WebhooksApiClient"]}/swagger/" },

                    AllowedScopes =
                    {
                        "webhooks"
                    }
                }
            };

            // MCP server: exchanges the incoming user token for an orders token. Only registered when a secret is configured.
            var mcpClientSecret = configuration["McpClientSecret"];
            if (!string.IsNullOrEmpty(mcpClientSecret))
            {
                clients.Add(new Client
                {
                    ClientId = "eshop-mcp",
                    ClientName = "eShop MCP Server",
                    AllowedGrantTypes = { TokenExchangeGrantType },
                    ClientSecrets =
                    {
                        new Secret(mcpClientSecret.Sha256())
                    },
                    AllowedScopes =
                    {
                        "orders"
                    },
                    AccessTokenLifetime = 300
                });
            }

            // Assistant host: exchanges the user token for an eshop-mcp token. Only registered when a secret is configured.
            var assistantClientSecret = configuration["AssistantClientSecret"];
            if (!string.IsNullOrEmpty(assistantClientSecret))
            {
                clients.Add(new Client
                {
                    ClientId = "eshop-assistant",
                    ClientName = "eShop Assistant",
                    AllowedGrantTypes = { TokenExchangeGrantType },
                    ClientSecrets =
                    {
                        new Secret(assistantClientSecret.Sha256())
                    },
                    AllowedScopes =
                    {
                        "eshop-mcp"
                    },
                    AccessTokenLifetime = 300
                });
            }

            // Assistant SPA: public client, code flow with PKCE. Only registered when its URL is configured.
            var assistantUiClient = configuration["AssistantUiClient"];
            if (!string.IsNullOrEmpty(assistantUiClient))
            {
                clients.Add(new Client
                {
                    ClientId = "eshop-assistant-ui",
                    ClientName = "eShop Assistant UI",
                    AllowedGrantTypes = GrantTypes.Code,
                    RequireClientSecret = false,
                    RequirePkce = true,
                    RequireConsent = false,
                    AccessTokenLifetime = 60*60*2, // 2 hours, because the SPA has no silent renew
                    RedirectUris = { $"{assistantUiClient}/auth/callback" },
                    PostLogoutRedirectUris = { $"{assistantUiClient}/" },
                    AllowedCorsOrigins = { assistantUiClient },
                    AllowedScopes =
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        "assistant"
                    }
                });
            }

            // Claude Code (MCP client): pre-registered public client, code flow with PKCE, because Identity has no
            // Dynamic Client Registration. Only registered when the flag is set; the AppHost sets it in run mode.
            if (bool.TryParse(configuration["ClaudeCodeClient"], out var claudeCode) && claudeCode)
            {
                clients.Add(new Client
                {
                    ClientId = ClaudeCodeClientId,
                    ClientName = "Claude Code",
                    AllowedGrantTypes = GrantTypes.Code,
                    RequireClientSecret = false,
                    RequirePkce = true,
                    // Any local page can start a flow for this public client, so the user confirms every time.
                    RequireConsent = true,
                    AllowRememberConsent = false,
                    // Must match "callbackPort" in .mcp.json.
                    RedirectUris = { "http://localhost:8765/callback" },
                    AllowedScopes =
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        "eshop-mcp"
                    },
                    // Claude Code adds offline_access to its scopes. A public client gets a new refresh token on each use.
                    AllowOfflineAccess = true,
                    RefreshTokenUsage = TokenUsage.OneTimeOnly,
                    AbsoluteRefreshTokenLifetime = 60*60*8, // 8 hours, not the default 30 days
                    AccessTokenLifetime = 600
                });
            }

            return clients;
        }
    }
}
