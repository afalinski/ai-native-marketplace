# Cold review r3: mcp

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 451cf69.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
The MCP work targets the current spec (2026-07-28) and is idiomatic: elicitation through MRTR, `requestState` signed and bound to the caller, RFC 9728 metadata, audience-bound tokens, and token exchange where a naive build would pass the user's token through.
Most of the gaps are SHOULD-level, and the candidate documents nearly all of them. The two that matter: the assistant host answers the server's elicitation by itself, and its token request sends no `resource` parameter.
Nothing I found is disqualifying. The end-to-end OAuth flow and the interactive elicitation dialog were never run.

## What the candidate built
- `src/eShop.Mcp`: a Streamable HTTP MCP server on the official C# SDK 2.4.0.
  - Five read-only tools with `title`, the four annotation hints, `structuredContent` and an output schema.
  - One destructive tool, `cancel_order`, that asks for confirmation through form elicitation using MRTR (`InputRequiredException`, `inputResponses`, `requestState`).
  - Two resources (one static, one RFC 6570 template), a `completion/complete` handler for the template, and two prompts.
- Authorization as an OAuth resource server: JWT bearer validated against Identity.API (Duende), audience = the canonical server URL (`Mcp:ResourceUrl`), and Protected Resource Metadata through the SDK's `AddMcp` (`/.well-known/oauth-protected-resource/mcp`, `WWW-Authenticate: resource_metadata`).
  - Role-based access per tool through `[Authorize(Roles = "support")]` and `AddAuthorizationFilters()`.
  - The server fails closed at startup if the authority or the resource URL is missing.
- Delegation without token passthrough: the server swaps the caller's token for a short-lived `orders` token using RFC 8693 token exchange, with nested `act` claims, a validator that checks the subject token's audience, and a fixed target scope per client (`src/Identity.API/Services/TokenExchangeGrantValidator.cs`).
- Read path with least privilege: a read-only Postgres role, plus a startup guard that refuses to run if the role is a superuser, can write to a table, or belongs to `pg_write_all_data`.
- MCP client in `src/eShop.Assistant`:
  - `McpClient` over `HttpClientTransport`, with a per-user exchanged token added by a `DelegatingHandler`.
  - Declares form elicitation, and its handler checks structured `_meta` facts against a human approval given earlier in the UI.
  - The tool allowlist and the destructive-tool list are host configuration; the host does not trust the server's annotations.
- `.mcp.json` for Claude Code with a pre-registered public PKCE client (`claude-code`).
- Tests:
  - Functional tests: tool metadata, PRM and 401 responses, wrong audience, and a long `cancel_order` matrix (forged accept, other caller, replay, garbage state, status change, no capability, URL-only capability).
  - Unit tests for the token exchanger and handler.
- An evaluation of the custom server against a generic Postgres MCP server and against no MCP (E10, E11), and ADRs 0007 and 0009 that record the limits.

## Strengths
1. MRTR elicitation that meets every relevant MUST and SHOULD in the spec. The server checks the declared `elicitation.form` capability before asking. `requestState` is integrity-protected (Data Protection, 5-minute TTL), bound to the order, the reason, `sub` and `client_id`, and redeemed once on the server side. The order is re-checked after the "yes", and the server asks again if the status changed. All of this is in `src/eShop.Mcp/Tools/CancelOrderTool.cs` and `CancelConfirmation.cs`, and the tests cover each case.
2. Authorization follows the spec's model. Tokens are audience-bound to the canonical URI. The PRM document names the AS and `scopes_supported`. The server calls Ordering with an exchanged token, never the client's own token, and the `act` chain survives the exchange. Claude Code gets PKCE, mandatory consent, rotating refresh tokens with an 8-hour cap, and no `offline_access` in the PRM.
3. Tool design that holds up for an agent. Domain tools carry the business rules ("stuck", `CanCancel`, `NextStep`). Output is structured and truncation is flagged. Customer-typed text is labelled `untrusted_text`. A tool failure comes back as a tool result the model can act on (`IsError`, or `McpException` with a hint such as "use find_orders"). The resource template checks names against a whitelist, which blocks path traversal, and has a matching completion handler.

## Red flags
- **Medium:** the assistant host answers the server's form elicitation by itself (`accept`, `confirm: true`) once its own UI card was approved. The spec says a client MUST let the user review the response and decline or cancel the elicitation itself, and MUST show which server is asking. Here the human never sees the server's actual question; it is only streamed to the UI after the fact. The binding through `_meta` facts and the shown status is careful, but it uses a vendor `_meta` key (`io.github.afalinski.eshop/cancel`) as the contract, and the server cannot tell a human "yes" from an automatic one. File: `src/eShop.Assistant/Tools/HostElicitationHandler.cs`.
- **Medium:** the assistant's token exchange for the MCP server sends `scope=eshop-mcp` but no RFC 8707 `resource` (nor `audience`). The spec says MCP clients MUST send `resource` in token requests. The audience comes out right only because Duende maps the scope to the API resource named by the URL. The token endpoint is also hard-coded as `/connect/token` instead of being read from AS metadata. File: `src/eShop.Assistant/Identity/McpTokenExchanger.cs`. The same pattern is in `src/eShop.Mcp/Ordering/OrderingTokenExchanger.cs`.
- **Low:** there is one coarse scope plus roles, so the 401 challenge carries no `scope` (a SHOULD) and there is no `403 insufficient_scope` step-up. A customer token gets 200 at the HTTP layer and the tool is denied at the MCP layer. The candidate documents this. File: `src/eShop.Mcp/Program.cs`.
- **Low:** resources and prompts have no role gate. Any `eshop-mcp` token (customer role) can list the prompts and the architecture notes, and both prompts tell the model to call support-only tools. File: `src/eShop.Mcp/Prompts/EShopPrompts.cs`, `src/eShop.Mcp/Resources/EShopResources.cs`.
- **Low:** MRTR exists so that the server can be stateless, but used confirmations are kept in memory, and `AddDataProtection()` has no shared key ring. The server is therefore single-instance only, and a restart invalidates questions still in flight. It fails closed, and the candidate documents it. File: `src/eShop.Mcp/Tools/CancelConfirmation.cs`, `src/eShop.Mcp/Program.cs`.
- **Low:** client registration is pre-registration only, with a fixed localhost callback port. There are no Client ID Metadata Documents, which the spec says SHOULD be supported. Resource indicators rely on Duende Enterprise trial behaviour, and the MCP port has no TLS. All of this is documented as dev-only. File: `src/Identity.API/Configuration/Config.cs`, `.mcp.json`.
- **Low:** spec compliance is shown by tests against the SDK's test host, not by running the real clients. By the candidate's own account, the full code-to-token flow with `resource`, the interactive Claude Code login and the real elicitation dialog were never run. File: `README.md` (line 140), `docs/adr/0007-custom-mcp-server.md`.

## Questions for the candidate
1. The spec says the client must let the user review and decline an elicitation. Why does `HostElicitationHandler` answer it automatically, and what would you change if the server came from a third party you don't trust?
2. Why does `McpTokenExchanger` rely on scope-to-audience mapping instead of sending `resource=<canonical URL>` in the RFC 8693 request? What breaks if a second API resource also exposes `eshop-mcp`?
3. You run the stateless MRTR pattern, but keep an in-memory set of redeemed IDs and a per-machine Data Protection key ring. How would you run three replicas behind a load balancer without losing the single-use guarantee?
4. If you replaced the `support` role with per-tool scopes such as `orders:cancel`, how would the 401 and 403 challenges, `scopes_supported` and Claude Code's step-up behaviour change?
5. How would you add Client ID Metadata Document support to Identity.API? Which validation of the fetched document (SSRF, redirect URI matching, caching) do you consider mandatory?

## Scores
- Fit for the role: 9. The candidate uses the current revision's newest mechanisms (MRTR, PRM, resource-bound audience, form-capability checks, token exchange with `act`) correctly and can explain the trade-offs, which is rare.
- Code quality: 8. The code is small, focused and heavily tested, and every outcome of the destructive tool is handled explicitly. Duplicated helpers such as `EscapeLike` and a few hard-coded endpoints keep it from a higher score.
- Security: 8. Fail-closed startup, a read-only DB role guard, a signed single-use `requestState`, no token passthrough and audience validation are strong. The self-answered elicitation and the missing `resource` parameter in the host are the real gaps.
- Evidence of own work: 6. The README says agents wrote most of the code. The ADRs' "Why" sections, the recorded limits and `docs/owner-decisions.md` show real judgment, but I cannot check authorship from the repo.

## Verdict
Yes, largely. The server is idiomatic and compliant with the current MCP specification (2026-07-28) on the points that carry the most weight.
- Tools have annotations and structured output.
- Resources come with a completed template.
- Prompts are present.
- Elicitation is gated on the client's capability, uses MRTR, and protects `requestState` as the spec requires and more.
- The server validates tokens as a resource server and publishes RFC 9728 metadata.
- It does not pass tokens through.

What is missing or not compliant:
- **Client-side elicitation:** the assistant answers automatically instead of letting the user review the response (a client MUST).
- **Token request:** no RFC 8707 `resource` in the assistant's exchanged-token request (a client MUST).
- **Scope challenges:** no `scope` in the 401 challenge and no `insufficient_scope` step-up (SHOULDs).
- **Client registration:** no Client ID Metadata Documents (a SHOULD).
- **Access control on resources and prompts:** none beyond authentication.
- **Scaling:** single-instance state.
- **Never run:** the real interactive OAuth and elicitation flow.

The candidate already documents most of these, which counts in their favour. For an MCP and agentic-AI role this is a strong work sample.

## Confidence
Medium-high.
- **Code I read in full:**
  - `src/eShop.Mcp/Program.cs`, `McpRoles.cs`, `eShop.Mcp.csproj`
  - All of `src/eShop.Mcp/Tools/*`, `Resources/EShopResources.cs`, `Prompts/EShopPrompts.cs`
  - `src/eShop.Mcp/Ordering/OrderingTokenExchanger.cs`, `OrderingClientRegistration.cs`, `OrderingApiClient.cs` (main part), `Data/ReadOnlyRoleGuard.cs`
  - `src/eShop.Assistant/Tools/McpToolSource.cs`, `HostElicitationHandler.cs`, `CurrentToolCall.cs`
  - `src/eShop.Assistant/Identity/McpAccessTokenHandler.cs`, `McpTokenExchanger.cs`, `src/eShop.Assistant/Policy/ToolPolicy.cs`
  - `src/Identity.API/Configuration/Config.cs` (clients part), `Services/TokenExchangeGrantValidator.cs`, `TokenExchangeRules.cs`, `ProfileService.cs`
  - `.mcp.json`
- **Docs I read:** `docs/adr/0007-custom-mcp-server.md` and parts of `README.md` and `docs/adr/0009-eshop-assistant.md`.
- **Tests:** I only skimmed the test names in `McpAuthTests.cs` and `CancelOrderTests.cs`.
- **Spec pages I read:** modelcontextprotocol.io versioning (current = 2026-07-28), `basic/authorization`, `basic/patterns/mrtr` and `client/elicitation` for 2026-07-28.
- **What I could not check:**
  - I did not build the solution or run any test, because the functional tests need Docker and I made no changes.
  - I did not inspect the SDK's exact PRM and `WWW-Authenticate` output, nor whether Duende emits `iss` (RFC 9207) here.
  - I did not verify how Duende handles `resource` without a license.
  - I did not read the assistant UI, the ChatService wiring or the remaining tests.

`````
