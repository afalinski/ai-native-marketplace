# Cold review r1: mcp

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: c9cb558.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
The MCP work is current and mostly idiomatic. The server targets revision 2026-07-28: it uses MRTR elicitation and protected resource metadata (RFC 9728), checks the token audience, and gets downstream tokens by RFC 8693 token exchange instead of passing the caller's token through.
There are three real gaps against the spec. The Identity server strips the RFC 8707 `resource` parameter, the elicitation `requestState` is not bound to the user, and the host answers elicitation for the user automatically. Smaller polish items are also missing: structured output, tool titles and completions.

## What the candidate built
- `src/eShop.Mcp`: an ASP.NET Core MCP server (C# SDK `ModelContextProtocol.AspNetCore` 2.4.0) over Streamable HTTP at `/mcp`. It has:
  - 6 tools: 5 read-only domain tools and `cancel_order`, marked `Destructive = true`.
  - 2 resources: a fixed `eshop://ordering/status-lifecycle` and a template `eshop://docs/architecture/{+name}`, guarded by an allowlist.
  - 2 prompts.
- Reads go through a Postgres role that is checked at startup to be read-only (`ReadOnlyRoleGuard`). Every query runs in a `READ ONLY` transaction with a statement timeout and a row limit, and the server streams limit+1 rows to report truncation.
- `cancel_order` asks for confirmation through MRTR form elicitation:
  - The first call throws `InputRequiredException` with a boolean `confirm` schema.
  - The question travels in `requestState`, which is encrypted, signed (Data Protection) and expires after 5 minutes.
  - The server reloads the order before it acts. It refuses clients that do not declare elicitation.
  - The cancel goes to Ordering.API with a token obtained by RFC 8693 exchange, carrying an `act` claim.
- Authorization:
  - JWT bearer with audience `eshop-mcp`.
  - `.AddMcp()` serves the protected resource metadata (`authorization_servers`, `scopes_supported`) and the `WWW-Authenticate: resource_metadata` challenge.
  - Per-tool `[Authorize(Roles = "support")]` with `AddAuthorizationFilters()`, so tools the user may not call are hidden from `tools/list`.
  - The server refuses to start without an authorization server configured.
- Identity.API (Duende):
  - A pre-registered public PKCE client `claude-code`: consent every time, rotating refresh tokens, 8-hour absolute lifetime.
  - A token exchange grant validator that checks the subject token's audience, the target scope and the `act` chain.
  - Middleware that drops the `resource` parameter for that one client and URL.
- `src/eShop.Assistant`: a host that is also an MCP client (`McpClient` over `HttpClientTransport`, created per request). It:
  - adds the exchanged token per request (`McpAccessTokenHandler`),
  - declares form elicitation,
  - has a host-side role allowlist and its own list of destructive tools (it does not trust the server's annotations),
  - shows an approval card in the UI, then auto-answers the server's elicitation once the user approved.
- `.mcp.json` with an `oauth` block for Claude Code.
- Functional tests:
  - auth: 401 with wrong audience, 401 with `resource_metadata`, the metadata document, role-filtered listing;
  - cancel: forged accept, accept for another order, garbage state, decline, cancel, timeout without retry;
  - resources and prompts.
- ADR-007 and an E10/E11 eval comparing the server against a generic Postgres MCP server and against no MCP. It reports honest, unflattering results.

## Strengths
1. **The human-in-the-loop design follows the spec and is checked by the server.** It uses MRTR `InputRequiredException` with `inputResponses` and `requestState`, which is the 2026-07-28 replacement for server-initiated `elicitation/create`. It checks the client's elicitation capability before asking. It rejects an accept that has no question behind it (signed state). It re-checks the order after the yes. Each of these paths has a test (`tests/eShop.Mcp.FunctionalTests/CancelOrderTests.cs`).
2. **The token handling is mature.** The server validates the audience and never passes the caller's token through. Downstream calls use RFC 8693 exchange with a narrowed scope, a 300 s lifetime, `act` delegation and an audience check on the subject token (`src/Identity.API/Services/TokenExchangeGrantValidator.cs`, `src/eShop.Mcp/Ordering/OrderingTokenExchanger.cs`). The host ignores the server's annotations and enforces its own destructive-tool list and role allowlist, as the spec's "annotations are untrusted" guidance says.
3. **The tools are designed for an agent.** Each tool does one task and carries the business rules (`can_cancel`, `next_step`, what "stuck" means). Results have truncation flags. Errors tell the model what to do next ("Use find_orders…"). Product text comes back in an `untrusted_text` field. Reads have several layers of least privilege. An eval measures the server against a generic SQL server instead of assuming it is better.

## Red flags
- **Medium.** The RFC 8707 `resource` parameter is stripped at the authorization server. The token audience is the logical name `eshop-mcp`, not the canonical server URI. The spec says the `resource` parameter MUST identify the server and tokens MUST be audience-bound per RFC 8707. The workaround is narrow (one client, one URL) and documented, and `aud` is still checked, so it is not a hole. But it is a deviation. File: `src/Identity.API/Services/McpResourceIndicatorMiddleware.cs`.
- **Medium.** The elicitation `requestState` is not bound to the user or client identity. Its payload is only order id, reason and status. The spec says "Servers MUST bind elicitation requests to the client and user identity". Any support user can replay another user's state for 5 minutes, and nothing stores a nonce (ADR-007 admits this). File: `src/eShop.Mcp/Tools/CancelConfirmation.cs`.
- **Medium.** The Assistant host answers the server's elicitation automatically. The user approves a host card that shows only order id and reason, both taken from the model's arguments. The server's own message, with buyer, total and status, is written to the trace while the handler already returns `accept`. The user therefore never reviews what the server asked, which weakens the spec's client duties ("allow users to review", "clear indication of which server is requesting"). Files: `src/eShop.Assistant/Tools/HostElicitationHandler.cs`, `src/eShop.Assistant.UI/src/components/ConfirmCard.tsx`.
- **Low.** `StatusAtAsk` is stored in `requestState` but never compared. A yes given for "status Submitted" is still applied after the order has moved to StockConfirmed. File: `src/eShop.Mcp/Tools/CancelConfirmation.cs`.
- **Low.** No `outputSchema` or `structuredContent`, although every read tool returns a typed record (`UseStructuredContent` is not set). The tools have no `Title` and no `OpenWorld = false` or `Idempotent` hints. Files: `src/eShop.Mcp/Tools/OrderTools.cs`, `src/eShop.Mcp/Tools/CatalogTools.cs`.
- **Low.** The template resource `architecture-doc` offers no completion handler and no listed concrete resources. The valid names show up only in an error message. Prompt arguments have no completions either. File: `src/eShop.Mcp/Resources/EShopResources.cs`.
- **Low.** Coarse authorization model:
  - one scope (`eshop-mcp`) plus an application role;
  - no `scope` in the `WWW-Authenticate` challenge, as far as the tests check;
  - no 403 `insufficient_scope` step-up path; a customer calling a support tool gets a tool-level denial.
  This is acceptable here, but it is not the scope pattern the spec describes. Files: `src/eShop.Mcp/Program.cs`, `tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs`.
- **Low.** Out-of-date docs and tests:
  - ADR-007 still says the cancel uses a client-credentials token, but the code uses token exchange.
  - The auth tests post `initialize`, a handshake that revision 2026-07-28 removed.
  Files: `docs/adr/0007-custom-mcp-server.md`, `tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs`.
- **Low (acknowledged).**
  - The Data Protection key ring is per machine, so the server cannot run as more than one replica.
  - The MCP port has no TLS.
  - Plain-HTTP metadata is allowed for loopback.
  All are documented as local-only. File: `src/eShop.Mcp/Program.cs`.

## Questions for the candidate
1. Why strip the `resource` indicator instead of defining a Duende `ApiResource` whose name is the canonical MCP URL? What breaks if a second MCP server trusts the same Identity.API and the same `eshop-mcp` audience?
2. The spec requires elicitation state to be bound to user and client identity. How would you add `sub` and `client_id` to `requestState`, and would you add a one-time nonce? Where would that store live once there are several replicas?
3. In the Assistant, the user approves before the server's elicitation arrives, and the handler then auto-accepts. Why not show the server's elicitation message (buyer, total, status) as the approval itself? What does a malicious or buggy server gain from your current order of steps?
4. Your read tools return typed records. Why no `outputSchema` or `structuredContent`? How would that change the Assistant's result truncation and the model's reliability?
5. Revision 2026-07-28 removed sessions and `initialize`, and added `server/discover`, `ttlMs`/`cacheScope` and the `Mcp-Method` header. What did the 2.4.0 SDK handle for you, and what did you check yourself? Have you seen a real terminal or VS Code elicitation dialog, or only the headless hook?

## Scores
- Fit for the role: 8. A server, a client and the OAuth integration built against the newest spec, with agent-oriented tool design and a measured eval, are exactly the target skills; the three spec deviations keep it from the top marks.
- Code quality: 8. The code is small, readable and well commented, with clear error paths and thorough functional tests; there are small leftovers (unused `StatusAtAsk`, out-of-date ADR text, tests that use `initialize`).
- Security: 7. Defence in depth is strong (read-only role guard, token exchange with `act`, audience checks, signed state, a host allowlist that does not trust annotations), but the user binding of `requestState`, the stripped resource indicator and the auto-accepted elicitation are real gaps.
- Evidence of own work: 5. The repo says agents wrote the code; the ADRs, the "Why" sections and the honest eval reporting show the decisions were the candidate's, but nothing in the code itself proves who wrote it.

## Verdict
Yes, mostly. The MCP usage is idiomatic and largely compliant with the current specification (2026-07-28), and it is ahead of most work samples:
- Tools have accurate `readOnly` and `destructive` annotations.
- Resources include a guarded template, and there are two useful prompts.
- Elicitation uses the new MRTR pattern correctly, with a capability check and a signed `requestState`.
- Protected resource metadata, the `WWW-Authenticate` discovery challenge, audience validation and the ban on token passthrough are all implemented.
- A pre-registered PKCE client is a permitted registration path.

It is not fully compliant in three places:
1. The RFC 8707 resource indicator is removed at the authorization server, and the token audience is a logical name rather than the canonical server URI.
2. The elicitation state is not bound to the user or client, which the spec makes a MUST.
3. The Assistant host answers elicitation itself, after an approval card that shows less than the server's question.

Missing, but optional or cosmetic:
- `outputSchema` and `structuredContent`
- tool titles, `openWorldHint` and `idempotentHint`
- completions for the resource template and prompt arguments
- a scope-based step-up (`insufficient_scope`) path
- Client ID Metadata Document support (the spec now prefers it over DCR)
- production readiness: TLS, a shared key ring, a nonce store

## Confidence
Medium-high.

Files I read:
- `src/eShop.Mcp`: `Program.cs`, `McpRoles.cs`, all tool, resource and prompt files, `CancelConfirmation.cs`, `OrderingTokenExchanger.cs`, `ReadOnlyDb.cs`, the csproj, part of `README.md`
- `src/eShop.Assistant`: `McpToolSource.cs`, `HostElicitationHandler.cs`, `McpAccessTokenHandler.cs`, `McpTokenExchanger.cs`, `CurrentToolCall.cs`, `ToolPolicy.cs`, part of `PolicyFunction.cs`; parts of `ConfirmCard.tsx`
- `src/Identity.API`: `McpResourceIndicatorMiddleware.cs`, `TokenExchangeGrantValidator.cs`, the client part of `Config.cs`, part of `Program.cs`
- `.mcp.json`, `Directory.Packages.props`, ADR-007
- test names in `McpAuthTests.cs`, `CancelOrderTests.cs` and `ResourcesAndPromptsTests.cs`, and the bodies of a few auth tests

Spec pages I read on modelcontextprotocol.io (revision 2026-07-28): the spec index, the changelog, Authorization, and Client / Elicitation.

What I could not check:
- I did not build or run anything, so I did not see the real `WWW-Authenticate` header or metadata document.
- I did not check how C# SDK 2.4.0 maps `McpException` to `isError` results, whether it adds a `scope` challenge, or whether it fully implements the stateless 2026-07-28 wire format.
- I did not read the security-considerations page, the MRTR pattern page, the Assistant chat and approval flow end to end, ADR-008/009, or the eval data.

`````
