# Cold review r2: security

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 5fa08e3.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
The candidate wrote a careful MCP resource server, an RFC 8693 token-exchange chain and a chat host with an approval step. Measured against the MCP authorization spec (2026-07-28), the core requirements are met. Their own documentation already states the remaining gaps.
The serious weaknesses come from upstream eShop (no audience validation, no order-ownership check). The candidate's new token types widen their reach, and the candidate patched only the cancel route.
None of it has been run against a real model or through the live Claude Code OAuth flow. The security claims are backed by tests, not by an end-to-end run.

## What the candidate built
- **`src/eShop.Mcp/` (new).** An MCP server on ASP.NET Core using ModelContextProtocol 2.4.0. It has five read tools, resources, prompts and one destructive tool, `cancel_order`.
  - JWT bearer auth with the audience bound to the canonical server URL (RFC 8707). The server refuses to start without `Identity:Url` or `Mcp:ResourceUrl` (`Program.cs:34-74`).
  - Protected Resource Metadata (RFC 9728) through `.AddMcp(...)`.
  - Role checks per tool (`[Authorize(Roles = "support")]`).
  - A read-only Postgres role, checked at startup (`ReadOnlyRoleGuard`).
- **Human confirmation for `cancel_order`** through MRTR elicitation (`InputRequiredException`). The pending question travels as a Data-Protection-signed, 5-minute, single-use `requestState`. It is bound to sub, client_id, order id, reason and the order status shown (`Tools/CancelConfirmation.cs:45-86`). The order is read again before the cancel is sent.
- **No token passthrough.** The MCP server exchanges the caller's token for an `orders` token (RFC 8693, client `eshop-mcp`) before calling Ordering.API (`Ordering/OrderingTokenExchanger.cs`). Retries are switched off for the unsafe PUT.
- **Identity.API changes.**
  - `TokenExchangeGrantValidator` / `TokenExchangeRules`: a per-client allowlist of source audience and target scope, with nested `act` claims.
  - New clients: `eshop-mcp`, `eshop-assistant`, the `eshop-assistant-ui` PKCE SPA, and the pre-registered public client `claude-code` with PKCE, forced consent and an 8 h rotating refresh token (`Configuration/Config.cs:236-334`).
  - Role claims in `ProfileService`, `subject_token` kept out of logs (`Program.cs:32`), and a `support` user seeded in Development only.
- **Ordering.API change:** a `CancelOrder` policy that requires `aud=orders`, plus the `support` role on delegated (`act`) tokens (`Extensions/CancelOrderPolicy.cs`).
- **`src/eShop.Assistant/` (new).** A chat host built on Microsoft.Extensions.AI.
  - Own audience validation (`assistant`), a per-user rate limit and a strict single-origin CORS policy.
  - A host-side tool allowlist per role. Destructive tools are named in host config; the server's annotations are not trusted.
  - Every tool call is logged and wrapped by `PolicyFunction`.
  - An approval card whose preview the host reads itself and never shows to the model.
  - An elicitation handler that answers "yes" only for the exactly approved call (`Tools/HostElicitationHandler.cs`).
  - Bounded per-user conversations, model-call and token budgets.
- **`src/eShop.Assistant.UI/` (new).** A React SPA using oidc-client-ts.
  - Tokens are kept in memory only; PKCE state lives in sessionStorage.
  - Markdown from the model is rendered without raw HTML, and images are removed (`components/Markdown.tsx`).
- **Prompt-injection work:**
  - The system prompt marks tool output as data, not instructions.
  - Catalog descriptions come back in a field named `untrusted_text`.
  - Experiments E9 and E11, with E11 openly marked "contaminated".
  - Claude Code guardrails: deny rules and a guard hook in `.claude/`.
- **Secrets:** Aspire generates persisted secret parameters (client secrets, DB password). I found no real secret committed. `.mcp.json` takes the GitHub PAT from `${GITHUB_PAT}`.
- **Tests:** functional tests in `tests/eShop.Mcp.FunctionalTests`, including wrong audience, logical-name audience, resource metadata, role filtering and cancel binding. Unit tests in `tests/eShop.Assistant.UnitTests` and `tests/Identity.UnitTests`.
- **Upstream, not the candidate's:**
  - The whole eShop shop, including `CancelOrderCommandHandler` (no ownership check).
  - `eShop.ServiceDefaults/AuthenticationExtensions.cs` (`ValidateAudience = false`).
  - `AddDeveloperSigningCredential` / `KeyManagement.Enabled = false` and `tempkey.jwk` in Identity.API.
  - The other GitHub workflows.

## Strengths
1. **The MCP authorization model is correct and fails closed.**
   - The server publishes RFC 9728 metadata, requires the canonical server URL as `aud` (RFC 8707), and will not start without it.
   - There are tests for a wrong audience and for a logical-name audience (`tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs:75-150`).
   - Tokens are never passed through: each hop exchanges (RFC 8693) under a strict per-client allowlist of source audience and target scope, and records the actor chain in `act` (`src/Identity.API/Services/TokenExchangeGrantValidator.cs:58-105`).
   - This is exactly what the spec's "MUST NOT accept or transit any other tokens" asks for.
2. **The destructive action is bound to a human decision, and the binding is cryptographic.**
   - The confirmation state is signed, encrypted, time-limited and single-use, bound to user, client, order, reason and shown status. A status change forces a new question (`src/eShop.Mcp/Tools/CancelConfirmation.cs`, `CancelOrderTool.cs:66-117`).
   - On the host side, the approval card's preview is read by the host, not the model. The allowlist and the destructive-tool list live in host config, not in server annotations (`src/eShop.Assistant/Policy/PolicyFunction.cs:62-89`, `appsettings.json`).
   - The role is enforced three times: at the host, by MCP `[Authorize]`, and by the Ordering policy.
3. **Token hygiene and honesty are good.**
   - Identity: PKCE everywhere, forced consent for the static `claude-code` client (the confused-deputy concern), a short access-token lifetime and one-time refresh tokens capped at 8 h, `subject_token` filtered from logs.
   - SPA: tokens in memory only, image and raw-HTML output blocked.
   - Errors: exception text is filtered before it reaches the model or the client.
   - Limits are documented, not hidden: ownership, audience, over-broad `orders` scope, HTTP only, keys per machine (`src/eShop.Mcp/README.md:140-160`, `docs/adr/0009-eshop-assistant.md:68`).

## Red flags
- **Medium.** New tokens are accepted far beyond their audience.
  - Upstream `AddDefaultAuthentication` sets `ValidateAudience = false`. So the candidate's new tokens are accepted by every other Ordering route (`PUT /ship`, `GET /{id}`, `POST /`) and by the other upstream APIs.
  - Those tokens are: the Claude Code token for the MCP URL with its 8 h refresh, the SPA token with `aud=assistant`, and the exchanged `orders` token that carries `role=support`.
  - The candidate added an audience check to `/cancel` only. Root cause is upstream: `src/eShop.ServiceDefaults/AuthenticationExtensions.cs:49`. The partial fix: `src/Ordering.API/Extensions/CancelOrderPolicy.cs:26`. The gap is documented in `docs/adr/0009-eshop-assistant.md:68`.
- **Medium.** A plain shopper token (`aud=orders`, no `act`) can still cancel any order. The policy lets non-delegated tokens through, and upstream `CancelOrderCommandHandler.cs:19-28` never checks ownership. The design decision is the candidate's and is documented: `src/Ordering.API/Extensions/CancelOrderPolicy.cs:33-34`.
- **Medium.** The security behaviour is not proven end to end.
  - The assistant is "verified by tests and in scripted mode, not with a real model" (`README.md`, stage 3b row).
  - The manual Claude Code OAuth/MCP demo "has not been run yet" (commit `f7c5b9e`).
  - The only live injection run, E11, is self-declared contaminated (`docs/experiments.md:188`).
  - In effect, prompt-injection resistance of the assistant has never been measured.
- **Low.** The exchanged `orders` token is over-scoped. `eshop-mcp` receives the whole `orders` API, and with `role=support` plus `act` it can also ship orders. Only the tool surface limits it (`src/Identity.API/Configuration/Config.cs:244-255`; acknowledged in `src/eShop.Mcp/README.md:147`).
- **Low.** The MCP server checks the audience and roles but never the scope.
  - It never sends a `scope` parameter in `WWW-Authenticate`, nor `403 insufficient_scope`. Role failures come back as filtered tools or MCP errors, not as the spec's 403 challenge.
  - These are SHOULD-level items in the spec's "Scope Selection Strategy" and "Scope Challenge Handling" (`src/eShop.Mcp/Program.cs:56-74`).
- **Low.** Untrusted text is labelled inconsistently.
  - Only catalog descriptions are tagged `untrusted_text`. Buyer names and order item names are also controlled by customers, yet they reach the model unlabelled.
  - The buyer name is also put into the human-facing confirmation text (`src/eShop.Mcp/Tools/CancelOrderTool.cs:160`).
  - The host then parses that free text with regexes to decide whether to auto-accept (`src/eShop.Assistant/Tools/HostElicitationHandler.cs:87-96`). It fails closed, but it is brittle and couples the two components through prose.
- **Low.** Model output can still carry clickable `http(s)` links. A prompt-injected answer can put data into a query string that leaks on one click. Images are already blocked (`src/eShop.Assistant.UI/src/components/Markdown.tsx:9`).
- **Low.** Everything runs over plain HTTP. `RequireHttpsMetadata` is off in Development or with a loopback authority, and bearer tokens cross plain HTTP on localhost. This is dev-only and acknowledged (`src/eShop.Mcp/Program.cs:61`, `src/eShop.Assistant/Program.cs:40`).
- **Low.** The replay protection and the confirmation keys are in memory or per machine. A restart or a second replica forgets which states were used; the status re-check limits the impact (`src/eShop.Mcp/Tools/CancelConfirmation.cs:80`; acknowledged in the README).
- **Low.** The read-only DB role is broader than the tools need: `SELECT` on every table in the schema, including buyers and payment methods, instead of views or columns (`eval/mcp/create-readonly-role.sql:19-20`).
- **Low.** The DB role password is passed as a command-line argument and as a `psql -v` value, so it shows in process listings (`eval/mcp/setup-db.ps1`).
- **Low (evidence, not a vulnerability).** `.claude/settings.json:3` sets commit attribution to an empty string. The agents' co-author trailers are therefore stripped, and git history alone cannot tell agent code from human code. The README does disclose that agents wrote most of the code.
- **Upstream, noted only.** Identity.API uses a developer signing key with key management disabled (`src/Identity.API/Program.cs:29,41`). The candidate did not change this.

## Questions for the candidate
1. Ordering accepts any Identity-issued token on every route except `/cancel`. Why patch only `/cancel` rather than setting `ValidateAudience = true` in the shared `AddDefaultAuthentication`? What would that have broken?
2. `HostElicitationHandler` decides whether to auto-accept a server question by running regexes over its human-readable text. What would a structured, signed binding between the approval card and the elicitation look like (for example, echoing the approval id in the elicitation `_meta`)? Why did you not use one?
3. The current MCP spec recommends Client ID Metadata Documents and calls DCR deprecated. You chose a pre-registered static `claude-code` client with a fixed localhost callback. What are the confused-deputy and redirect risks of that choice, and how does `RequireConsent = true` address them?
4. What is your plan to measure the assistant's prompt-injection resistance with a real model, given that E11 was contaminated? How would you stop the model from seeing the test harness?
5. The exchanged `orders` token can ship orders even though the MCP server only cancels. How would you narrow it: a dedicated `orders.cancel` scope, a resource-specific audience, or per-route policies in Ordering?

## Scores
- **Fit for the role: 8.** Deep, spec-literate work on MCP auth (RFC 9728/8707/8693, MRTR elicitation, scope and consent) and on agent guardrails, which is exactly this role's area.
- **Code quality: 7.** Clean, well-commented, fail-closed code with targeted tests. Some complexity (regex parsing of prose, approval state spread across stores) suggests it was over-iterated during review rounds.
- **Security: 7.** The candidate's own layers are strong and correctly composed. Medium-level gaps remain at the upstream boundary (audience, ownership, broad scope), and no end-to-end run validates the controls.
- **Evidence of own work: 5.** ADRs, owner decisions and experiments show real decision-making, but the author says agents wrote most of the code and the AI attribution in commits is switched off, so individual authorship of the code cannot be verified.

## Verdict
On authentication, token handling and MCP authorization, this is above-average work for the role. The MCP server meets the MUST requirements of the current MCP authorization spec:
- protected resource metadata;
- audience bound to the canonical URI and validated;
- no token passthrough, with RFC 8693 exchange instead;
- PKCE and a sanctioned pre-registered client.

The destructive tool is protected by a well-designed, cryptographically bound human confirmation, enforced in depth.

Prompt-injection defences rest on the right idea: the model only proposes calls, and the host decides with allowlists and human approval. However:
- labelling of untrusted data is partial;
- link exfiltration is still possible;
- the defences have never been tested against a real model.

The remaining risks are mostly upstream (no audience validation, no order-ownership check). The candidate documents them honestly but leaves them open, and their new token types widen their reach. I found no committed secrets.

Recommendation: advance to interview. Probe the questions above, especially whether the candidate understands the code the agents wrote.

## Confidence
Medium.

**What I read:**
- Root and stage material: `README.md`, `.mcp.json`, `.claude/settings.json`, `.github/workflows/claude-code-review.yml`.
- eShop.Mcp: `src/eShop.Mcp/Program.cs`, `McpRoles.cs`, `Tools/CancelOrderTool.cs`, `Tools/CancelConfirmation.cs`, `Tools/OrderTools.cs` (first 150 lines), part of `Tools/CatalogTools.cs`, `Resources/EShopResources.cs`, `Ordering/OrderingTokenExchanger.cs`, `Ordering/OrderingClientRegistration.cs`, and the threat-model and limits sections of `src/eShop.Mcp/README.md`.
- Identity.API: the full candidate diff (`Config.cs`, `Program.cs`, `ProfileService.cs`, `TokenExchangeGrantValidator.cs`, `TokenExchangeRules.cs`, `UsersSeed.cs`).
- Ordering.API: the candidate diff and upstream `CancelOrderCommandHandler.cs`.
- AppHost: the `AppHost.cs` diff and `AssistantExtensions.cs`.
- eShop.Assistant: `Program.cs`, `Policy/ToolPolicy.cs`, `Policy/PolicyFunction.cs`, `Policy/DestructivePreviews.cs`, `Tools/HostElicitationHandler.cs`, `Tools/McpToolSource.cs`, `Chat/UserToolset.cs`, `Chat/ChatService.cs`, `Api/ChatEndpoints.cs`, part of `Approvals/ApprovalStore.cs`, `Identity/*`, `Prompts/*`, `appsettings.json`.
- UI: `src/auth.ts`, `components/Markdown.tsx`, `index.html`.
- Eval and tests: `eval/mcp/setup-db.ps1`, `eval/mcp/create-readonly-role.sql`, `TestTokens.cs` and the test names in `McpAuthTests.cs`.
- Docs: the E11 section of `docs/experiments.md`, grep hits in `docs/adr`.
- Upstream: `src/eShop.ServiceDefaults/AuthenticationExtensions.cs` (grep only).
- Web: the MCP authorization specification (modelcontextprotocol.io/specification/latest/basic/authorization, revision 2026-07-28).

**What I could not check:**
- I did not build or run anything, so no tests and no live OAuth flow.
- I could not confirm whether ModelContextProtocol 2.4.0 adds `scope` to `WWW-Authenticate` or binds sessions to the user.
- I could not confirm how Duende handles the `resource` parameter at runtime.
- I did not read the pipeline (`tools/pipeline`), the guard hooks, the remaining UI components, `ConversationStore`, `BudgetChatClient`, the ADR "Why" sections or `docs/owner-decisions.md`.
- I did not read the spec's separate security-considerations page.
- The authorship score rests on git metadata and the README's own statement, not on any independent evidence.

`````
