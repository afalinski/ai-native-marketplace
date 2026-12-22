# Cold review r3: security

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 451cf69.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
This is a fork of dotnet/eShop. On top of it the candidate added an OAuth-protected MCP server (eShop.Mcp), RFC 8693 token exchange in Identity.API, ownership and audience checks in Ordering, and an assistant host with a SPA that applies a role allowlist and asks a person before any destructive call.
Token audience binding, the ban on token passthrough, and the human confirmation tied to one specific call are all done well and are tested. No high-severity issue found. The remaining gaps are mostly upstream weaknesses the candidate wrote down but did not fix, plus a few "SHOULD" items from the MCP spec.

## What the candidate built
(Upstream = dotnet/eShop; commits by Safia Abdalla, James Montemagno and others. Candidate = 164 commits by "Andrei Falinski"/"Andrey Falinsky", starting 48cb4be on 2026-11-12. The README says AI agents wrote most of the code from specs kept in the repo, and the candidate made the decisions and reviewed the changes.)
- `src/eShop.Mcp` (new): MCP server on Streamable HTTP, built on ModelContextProtocol.AspNetCore 2.4.0.
  - JWT bearer auth. The audience must be the server's canonical URL (`Program.cs:43-65`).
  - RFC 9728 Protected Resource Metadata (`Program.cs:66-74`).
  - Tools filtered by role with `[Authorize(Roles="support")]`: five read tools and one `cancel_order`.
  - Database access through a read-only Postgres role. At startup a guard refuses to run if the connection could write (`Data/ReadOnlyRoleGuard.cs`). Every query runs in a `READ ONLY` transaction with a statement timeout (`Data/ReadOnlyDb.cs:94-97`).
- `cancel_order` (`Tools/CancelOrderTool.cs`) asks the user through an MRTR form elicitation. The answer is bound to a signed, time-limited, single-use `requestState` that names order, reason, `sub` and `client_id` (`Tools/CancelConfirmation.cs`). The order is re-read on every call and the question is asked again if its status changed.
- `src/eShop.Mcp/Ordering/OrderingTokenExchanger.cs`: before calling Ordering, the server exchanges the caller's token for a 5-minute `orders` token. It does not pass the caller's token through.
- `src/Identity.API`:
  - `Services/TokenExchangeGrantValidator.cs` and `TokenExchangeRules.cs`: a per-client allowlist that fixes the source audience and the single target scope, and nests `act` claims for chained exchanges.
  - `Configuration/Config.cs`: API resource named by the MCP URL (RFC 8707); clients `eshop-mcp` and `eshop-assistant` (confidential, exchange grant only, 300 s tokens), `eshop-assistant-ui` (PKCE), and `claude-code` (PKCE, consent required every time, one-time refresh tokens, 8 h absolute lifetime).
  - Roles added to issued claims in `ProfileService.cs`; `subject_token` filtered out of logs in `Program.cs:31-32`; support user seeded in Development only (`UsersSeed.cs`).
- `src/Ordering.API`:
  - Audience validation turned back on for Ordering (`Extensions/Extensions.cs`).
  - `CancelOrderPolicy`: audience `orders`, and a delegated token (one with `act`) must also carry the support role.
  - Buyer-or-support ownership check on cancel (`Apis/OrdersApi.cs`).
  - `ShipOrderPolicy` rejects delegated tokens.
- `src/eShop.Assistant` (new host):
  - JWT audience `assistant`, CORS for one exact origin, per-user rate limit.
  - Second token exchange to reach the MCP server (`Identity/*`).
  - Role allowlist enforced in host code (`Policy/ToolPolicy.cs`, `PolicyFunction.cs`).
  - Approval card whose preview comes from a `get_order` call made by the host, not from model text (`Policy/DestructivePreviews.cs`).
  - Approval store bound to user, conversation, tool-call id, order and reason (`Approvals/ApprovalStore.cs`).
  - Elicitation handler that answers only from structured `_meta`, never by parsing the message (`Tools/HostElicitationHandler.cs`).
  - Token and turn budgets; tool results truncated.
- `src/eShop.Assistant.UI`: React SPA.
  - oidc-client-ts with tokens kept in memory only (`src/auth.ts:16`).
  - Markdown from the model rendered with no raw HTML, no images and no clickable links (`src/components/Markdown.tsx`).
- AppHost: secrets come from generated Aspire parameters persisted in user-secrets, so nothing secret is committed (`AppHost.cs:25,45`; `AssistantExtensions.cs:21`). `.mcp.json` sets up OAuth for Claude Code.
- Large test suites: `tests/eShop.Mcp.FunctionalTests` (auth, audience, PRM, role filtering, cancel flow), `tests/Identity.UnitTests` (exchange rules), `tests/eShop.Assistant.UnitTests` (policy, approvals, elicitation, injection replay), plus Ordering access tests.

## Strengths
1. **Tokens are bound to their audience on every hop and are never passed through.** The MCP server only accepts tokens whose `aud` is its canonical URL; a logical name such as `eshop-mcp` gets a 401 (`src/eShop.Mcp/Program.cs:59-63`, tested in `tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs:74-104`). Each downstream call uses a narrow token from RFC 8693 exchange that carries an `act` chain (`src/Identity.API/Services/TokenExchangeGrantValidator.cs:236-289`). This matches the spec rules "MUST validate audience" and "MUST NOT accept or transit any other tokens".
2. **Defence against prompt injection is layered and enforced in code, not by the prompt.**
   - Tool visibility is checked both on the MCP server (`[Authorize]`) and in the host (`PolicyFunction.cs:141-163`).
   - Destructive calls need a person's approval, and the card preview is read by the host itself.
   - Elicitation is answered only for the exact approved call, from `_meta`, once, and only when the status matches (`HostElicitationHandler.cs:299-317`).
   - Text from customers is labelled as untrusted in tool descriptions.
   - The output channels an attacker could use to send data out (images, links) are removed (`Markdown.tsx:27-41`).
3. **The design fails closed, and the work is honest about its limits.**
   - The server refuses to start without `Identity:Url` or `Mcp:ResourceUrl`, or with a database role that can write (`Program.cs:34-48, 88-90`).
   - Every exchange-only client gets a 300 s token lifetime; the `claude-code` client requires consent every time.
   - No secrets are committed.
   - What was not done is written down: no DCR or CIMD, no TLS on the MCP port, interactive login not run, upstream audience gaps (README.md:140, `docs/adr/0009-eshop-assistant.md:69`).

## Red flags
- **Medium:** Tokens issued for the MCP server can be replayed against other services. Upstream `AddDefaultAuthentication` turns audience validation off (`src/eShop.ServiceDefaults/AuthenticationExtensions.cs:49`; upstream code). The candidate fixed this only for Ordering. Basket.API and Webhooks.API still accept any token from Identity, including the new MCP-URL token held by a third-party MCP client (Claude Code) and the `assistant` token held in the SPA. The candidate's design adds new token audiences to this gap. It is documented as a known limitation in `docs/adr/0009-eshop-assistant.md:69` but not fixed.
- **Medium:** Several Ordering endpoints are left as upstream wrote them, so authorization stops at cancel. `GET /api/orders/{id}` returns any order (IDOR). `PUT /api/orders/ship` lets any user ship any order with a plain token (`src/Ordering.API/Extensions/ShipOrderPolicy.cs:83` keeps "as upstream"). The root cause is upstream, but it sits next to the work the candidate presents. Documented in ADR-009:69.
- **Low:** The 401 challenge has no `scope` parameter, and role failures are not reported as 403 `insufficient_scope`. The current MCP spec (2026-07-28) says both SHOULD be there. The server only sets `ScopesSupported` and enforces roles inside tools rather than with scopes (`src/eShop.Mcp/Program.cs:66-74`). The access token's `scope` claim is never checked; the audience alone gates access.
- **Low:** Client registration is pre-registration only, and the MCP endpoint runs on plain HTTP (`src/Identity.API/Configuration/Config.cs` `claude-code` client; `src/eShop.AppHost/AssistantExtensions.cs:75`; `.mcp.json`). The current spec says clients and authorization servers SHOULD support Client ID Metadata Documents (DCR is deprecated), and requires HTTPS outside localhost. This is acceptable for local development and is disclosed.
- **Low:** Customer-typed text goes into the confirmation question shown to the person. `BuildMessage` puts the untrusted `BuyerName` and the model-chosen `reason` into the elicitation message (`src/eShop.Mcp/Tools/CancelOrderTool.cs:400-406`). A malicious buyer name could mislead the person reading the dialog in Claude Code. The assistant host is protected because it reads `_meta`, but plain MCP clients only show the message.
- **Low:** The single-use confirmation guarantee works for one instance only. Redeemed state ids are kept in memory (`src/eShop.Mcp/Tools/CancelConfirmation.cs:113`), and `AddDataProtection()` uses default key storage (`Program.cs:30`). With more than one replica a `requestState` could be redeemed once per instance. The comment in the code says this.
- **Low:** An exchanged token can outlive the token it came from. The validator does not cap the new token's expiry at the subject token's `exp`, so it can live up to 300 s longer (`src/Identity.API/Services/TokenExchangeGrantValidator.cs:286-289`; `Config.cs` `AccessTokenLifetime = 300`).
- **Low:** The read-only database role is broader than it needs to be. It gets `SELECT ON ALL TABLES` in the ordering schema, including payment-method data, although the tools read only a few columns (`eval/mcp/create-readonly-role.sql:19`). Column-level grants or a view would follow least privilege more closely.
- **Upstream, not the candidate's:** `src/Identity.API/tempkey.jwk`, and `AddDeveloperSigningCredential` with `KeyManagement.Enabled = false` (`src/Identity.API/Program.cs`).

## Questions for the candidate
1. Your MCP and assistant tokens are accepted by Basket.API and Webhooks.API because audience validation is off there. Why did you document this rather than turning audience validation on for those services too, and what would break if you did?
2. Roles decide which MCP tools are visible, but scopes do not. How would you change the server to emit `scope` and `insufficient_scope` challenges so that Claude Code could step up authorization, as the 2026-07-28 spec suggests?
3. The assistant host answers the server's elicitation on the user's behalf, based on its own approval card. How do you justify that against the expectation that a person answers an elicitation, and what stops a compromised host from auto-accepting?
4. How would `CancelConfirmation`'s single-use guarantee and the Data Protection keys work with three replicas behind a load balancer?
5. Moving from pre-registration to Client ID Metadata Documents: what would you need to change in Identity.API, and how would you handle redirect URI validation and the consent screen for arbitrary clients?

## Scores
- Fit for the role: 9 — The work shows practical command of the MCP authorization spec (RFC 9728, RFC 8707, no token passthrough), elicitation and MRTR, agent tool policy, and defences against prompt injection, which is close to exactly what the role asks for.
- Code quality: 8 — The code is small and well commented, fails closed, uses parameterised SQL with escaped LIKE patterns, and has thorough tests; deductions for dense, defensive code paths that are hard to follow (approval, elicitation and status re-asking).
- Security: 8 — There are no high-severity issues and the core MCP auth and agent safety layers are strong; what remains is mostly upstream audience and IDOR gaps the candidate documented but left, plus SHOULD-level spec items.
- Evidence of own work: 6 — The ADRs, the "Why" sections, owner-decisions.md and experiment logs show design ownership, but the README says agents wrote most of the code, so how much code the candidate personally wrote cannot be measured from the repository.

## Verdict
Authentication and token handling are strong: audiences are bound to the canonical URL, tokens are exchanged on both hops instead of passed through, `act` chains are kept, token lifetimes are short, and the SPA keeps tokens in memory only. Defences against prompt injection are well above average for a work sample, because they rest on enforcement in code, a human approval bound to one call, and output rendering with no exfiltration paths, not on the prompt. Nothing secret is committed. Against the current MCP authorization specification (2026-07-28), every MUST I checked is met: Protected Resource Metadata, audience validation, no token passthrough, PKCE with a pre-registered client, 401 with `resource_metadata`. The SHOULD-level items are missing: `scope` in the challenge, `insufficient_scope` step-up, Client ID Metadata Documents, and HTTPS beyond localhost. The main real risk is upstream: Basket.API and Webhooks.API skip audience validation, so the new MCP and assistant tokens can be replayed there. The candidate documented this but did not fix it. Overall this is a credible, security-aware piece of MCP and agentic engineering. I recommend advancing the candidate and using the questions above to test how deep their own understanding goes, given that agents wrote most of the code.

## Confidence
Medium-high.

**Read in full:**
- `src/eShop.Mcp`: `Program.cs`, `McpRoles.cs`, `Tools/OrderTools.cs`, `CancelOrderTool.cs`, `CancelConfirmation.cs`, `CatalogTools.cs`, `Ordering/OrderingTokenExchanger.cs`, `OrderingApiClient.cs`, `Data/ReadOnlyDb.cs`, `ReadOnlyRoleGuard.cs`, `Properties/launchSettings.json`.
- Identity.API diff: `Config.cs`, `Program.cs`, `ProfileService.cs`, `TokenExchangeGrantValidator.cs`, `TokenExchangeRules.cs`, `UsersSeed.cs`.
- Ordering.API diff: `OrdersApi.cs`, `OrderQueries.cs`, `CancelOrderPolicy.cs`, `ShipOrderPolicy.cs`, `Extensions.cs`.
- `src/eShop.ServiceDefaults/AuthenticationExtensions.cs` (upstream).
- `src/eShop.Assistant`: `Program.cs`, `Identity/*`, `Api/ChatEndpoints.cs`, `Policy/PolicyFunction.cs`, `ToolPolicy.cs`, `Approvals/ApprovalStore.cs`, `StoreApprovalGate.cs`, `Tools/HostElicitationHandler.cs`, `McpToolSource.cs`, `Chat/UserToolset.cs`, `Prompts/*`, `appsettings.json`.
- `src/eShop.Assistant.UI`: `src/auth.ts`, `src/components/Markdown.tsx`.
- `src/eShop.AppHost/AppHost.cs` and `AssistantExtensions.cs`.

**Read in part:** `.mcp.json`, README excerpts, the "Why" section and line 69 of ADR-009, `ConversationStore`, `ChatService`, `DestructivePreviews`, the list of tests in `McpAuthTests.cs`, `eval/mcp/create-readonly-role.sql`.

**Web:** I read the current MCP authorization page, https://modelcontextprotocol.io/specification/latest/basic/authorization (version 2026-07-28). I did not read the linked security-considerations and client-registration subpages.

**Not checked:**
- I ran nothing: no build, no tests, no live OAuth flow.
- Whether the SDK 2.4.0 implementation of the PRM path and WWW-Authenticate header, and its MCP session binding, behave as the tests claim.
- Whether Duende emits RFC 9207 `iss`.
- The other assistant classes, the UI components apart from the two above, the pipeline and tools folders, and most docs.
- Files that may hold secrets were blocked by a local guard. I relied on `git ls-files` and the Aspire parameter code to conclude that no secrets are committed.

`````
