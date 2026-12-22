# Cold review r2: mcp

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 5fa08e3.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
The server is a strong, mostly spec-compliant MCP server written against revision 2026-07-28 with the C# SDK 2.4.0. It has tool annotations, structured output, MRTR elicitation with signed `requestState`, RFC 9728 metadata, RFC 8707 audience binding, and RFC 8693 token exchange in place of token passthrough.
The gaps are in authorization granularity: one coarse scope, role checks with no scope challenge or step-up path, and no CIMD. A client host also answers elicitation automatically by running regexes on the message text.
Resources and prompts are correct but thin.

## What the candidate built
- `src/eShop.Mcp`: a Streamable HTTP MCP server (`ModelContextProtocol.AspNetCore` 2.4.0) with:
  - five read tools (`search_catalog`, `get_order`, `find_orders`, `find_stuck_orders`, `get_buyer_summary`), all with `ReadOnly`/`Idempotent`/`OpenWorld=false` hints and `UseStructuredContent`
  - one destructive tool (`cancel_order`, `Destructive=true`)
  - one static resource, one resource template (`eshop://docs/architecture/{+name}`) with a `completion/complete` handler
  - two prompts
- Authorization:
  - JWT bearer with the audience set to the canonical server URL (`Mcp:ResourceUrl`)
  - protected resource metadata via `.AddMcp(...)` at `/.well-known/oauth-protected-resource/mcp`
  - `[Authorize(Roles="support")]` with `AddAuthorizationFilters()`, so tools the caller may not use are hidden from `tools/list` and refused on `tools/call`
  - the server refuses to start without `Identity:Url` or a valid resource URL
- Human-in-the-loop cancel:
  - The first call throws `InputRequiredException` with a form elicitation (a boolean `confirm`). The retry carries `inputResponses` and a `requestState`, which is encrypted with Data Protection, valid for 5 minutes, usable once, and bound to the order, the reason, `sub` and `client_id`.
  - On the retry the server loads the order again. If the status changed, it asks again.
  - If the client did not declare elicitation, the call fails with `isError` and nothing is cancelled.
- Downstream call: the server exchanges the caller's token (RFC 8693, client `eshop-mcp`, scope `orders`) and calls Ordering.API with the new token. It never forwards the MCP token and never writes to the database.
- Read safety: a startup guard checks that the Postgres role is read-only, queries run in read-only transactions with timeouts, row limits and parameters, and product descriptions come back labelled as `untrusted_text`.
- Identity.API: an API resource named by the MCP URL; a pre-registered public client `claude-code` (PKCE, consent, one-time refresh tokens); a confidential token-exchange client `eshop-assistant`.
- Client side, `src/eShop.Assistant`:
  - an `McpClient` over `HttpClientTransport` that declares form elicitation
  - a per-request delegating handler that exchanges the user's token for an `eshop-mcp` token
  - a host elicitation handler tied to an approval card in the UI
  - a policy layer (role allow-list, approval for destructive tools)
- Tests:
  - functional tests for auth: wrong audience, no token → 401 with `resource_metadata`, PRM content, role filtering
  - about 20 cancel/elicitation cases: forged accept, another caller, replay, garbage state, status change
- Documentation: ADR-007/009, the server README with a threat model and known limits, and the E10/E11 experiments.

## Strengths
1. **Correct use of the newest elicitation model.** MRTR (`InputRequiredException`, `inputResponses`, `requestState`) is used as the spec intends. The state is protected for integrity and confidentiality, used once, and bound to user and client (spec: servers "MUST bind elicitation requests to the client and user identity"). The status is re-checked after the yes. Decline, cancel, `confirm=false` and a missing capability are each tested.
2. **Authorization done the way the MCP spec intends.**
   - RFC 9728 metadata is published with the path-suffixed well-known URL, and the 401 carries `resource_metadata`.
   - The audience is the canonical URL, not a logical name, and a test (`LogicalNameAsAudience_401`) proves that tokens for a logical name are refused.
   - Nothing starts without its configuration.
   - Token exchange for the downstream API avoids the forbidden token-passthrough pattern on both hops (Assistant → MCP and MCP → Ordering).
3. **Idiomatic, model-friendly tool design.**
   - Each tool does one task and carries its business rules (`CanCancel`, `NextStep`, the meaning of "stuck").
   - Every tool has accurate annotations and a typed structured output.
   - Results are bounded and report truncation.
   - Errors tell the model what to do next ("Use find_orders to search").
   - Untrusted data is labelled.
   - The destructive tool is the only write and goes through the domain API.

## Red flags
- **Medium.** The client answers elicitation automatically, deciding by regexes over the server's free-text `message`. It extracts the order id and the status from the text and then returns `accept` with no further user step. The spec says clients MUST let users review a form before sending. Here the earlier approval card stands in for that review, which is defensible, but the protocol contract now depends on the exact wording of a human-readable string. Changing the message format breaks or weakens the check. Structured data (for example `const`/default fields or `_meta`) would be the idiomatic channel. `src/eShop.Assistant/Tools/HostElicitationHandler.cs`
- **Medium.** Authorization is coarse and gives no hint for step-up.
  - There is a single scope (`eshop-mcp`) for both reads and a destructive write, and permissions come from a role claim, not from scopes.
  - A refusal comes back as JSON-RPC `InvalidRequest "Access forbidden"`, not as the 403 `insufficient_scope` that the spec describes.
  - Nothing shows a `scope` parameter in `WWW-Authenticate`: the test checks only for `resource_metadata`.
  - Every token issued to Claude Code for a support user can cancel orders.
  
  `src/eShop.Mcp/Program.cs`, `tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs`
- **Medium.** The exchanged downstream token has more power than the tool needs. Scope `orders` covers every Ordering.API endpoint (ship included), and Ordering does not check who owns the order. The candidate documents this, but the confused-deputy risk is real. `src/Identity.API/Configuration/Config.cs`, `src/eShop.Mcp/README.md`
- **Low.** There is no Client ID Metadata Document and no DCR support. Only a pre-registered `claude-code` client with a fixed callback port exists. The spec allows this, but it says CIMD SHOULD be supported. `src/Identity.API/Configuration/Config.cs`, `.mcp.json`
- **Low.** The MCP endpoint and the canonical resource URL are plain HTTP, and HTTPS metadata checks are relaxed on loopback. This is documented as local-only, but it is not a production-shaped deployment. `src/eShop.Mcp/Properties/launchSettings.json`, `src/eShop.Mcp/Program.cs`
- **Low.** The server checks only that `ClientCapabilities.Elicitation` is present, not that form mode is among the declared modes. A URL-only client would still receive a form request (spec: servers "MUST NOT send elicitation requests with modes that are not supported by the client"). `src/eShop.Mcp/Tools/CancelOrderTool.cs`
- **Low.** On the client side, the Assistant builds a new `McpClient` for every chat request, with a raw `new HttpClientHandler()` instead of `IHttpClientFactory`, and calls `tools/list` on every turn. There is no caching and no `listChanged` handling. `src/eShop.Assistant/Tools/McpToolSource.cs`
- **Low.** Resources and prompts are minimal.
  - There are no `title` or annotations (`audience`, `priority`) on resources or prompts.
  - There is no completion for the prompt argument `order_id`.
  - The prompts return a single string and do not embed resources.
  - Resource template errors are raised as a generic `McpException`.
  
  `src/eShop.Mcp/Resources/EShopResources.cs`, `src/eShop.Mcp/Prompts/EShopPrompts.cs`
- **Low.** The replay protection and the Data Protection keys are per instance and in memory, so the design does not scale out. This is documented. `src/eShop.Mcp/Tools/CancelConfirmation.cs`
- **Low.** One test calls `cancel_order` with `orderId` instead of `order_id`. The test passes only because the auth filter refuses the call first. `tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs`

## Questions for the candidate
1. Why gate tools by a role claim and not by scopes (for example `orders.read` and `orders.cancel`)? How would a client learn that it needs more permission and step up, given that the server answers with a JSON-RPC "Access forbidden" and not a 403 `insufficient_scope`?
2. Your Assistant returns `accept` to the server's elicitation without showing that exact form to the user, and decides by parsing the message text. How does that square with the client MUST to let users review a form, and why not carry the order id and status in structured fields?
3. Which spec rule does your signed, single-use `requestState` satisfy? What breaks with two replicas behind a load balancer, and how would you fix it?
4. Ordering accepts any `orders`-scoped token and does not check who owns the order. How would you narrow the exchanged token (a dedicated scope, `act`/`may_act` claims, a check in Ordering) so the MCP server cannot become a confused deputy?
5. The spec says CIMD SHOULD be supported and marks DCR as deprecated. What would it take to drop the pre-registered `claude-code` client and support CIMD in Duende, and what does the fixed callback port cost you today?

## Scores
- **Fit for the role: 8.** The candidate shows working knowledge of the current revision (MRTR, per-request capabilities, RFC 9728/8707/8693, annotations, structured output) and builds both an MCP server and an MCP client with a real human-in-the-loop flow, which is beyond tutorial level.
- **Code quality: 7.** The code is clean, well commented and heavily tested. Weak points are the regex coupling on the client, the per-request client construction, and some thin parts (resources, prompts, one wrong test argument).
- **Security: 8.** Defence in depth is genuine (read-only role guard, audience binding, no token passthrough, signed one-time confirmation state), and the limits are stated honestly. Points are lost for the coarse scope, the over-broad downstream token and HTTP-only transport.
- **Evidence of own work: 5.** The README says AI agents wrote most of the code from specs. The ADRs, the "Why" sections, the owner-decisions log and the experiments suggest real design ownership, but I cannot verify who wrote what.

## Verdict
Largely yes. The server and client usage is idiomatic and compliant with the current MCP specification (2026-07-28) where it matters most:
- tool design and annotations
- structured content
- MRTR-based elicitation with state bound to user and client and protected for integrity
- RFC 9728 protected resource metadata
- RFC 8707 audience validation
- no token passthrough

What is missing or weak:
- Scope-based authorization with `insufficient_scope` 403 challenges and step-up. Today there is one scope and the gating is by role.
- CIMD support. Today there is only a pre-registered client.
- A check that the client supports form-mode elicitation.
- A structured, non-regex contract between the elicitation question and the host's automatic answer.
- Richer resources and prompts: titles, annotations, prompt-argument completion.
- HTTPS and multi-instance state for anything beyond local use.

None of these are disqualifying. Overall this is above-average evidence of MCP and agentic-AI engineering skill.

## Confidence
Medium.

Read in full or in relevant part:
- `src/eShop.Mcp/Program.cs`, `McpRoles.cs`, the csproj, the README, `Properties/launchSettings.json`
- every file under `src/eShop.Mcp/Tools`, plus `Resources/EShopResources.cs`, `Prompts/EShopPrompts.cs`, `Ordering/OrderingTokenExchanger.cs`, `Data/ReadOnlyRoleGuard.cs`
- `src/eShop.Assistant/Tools/McpToolSource.cs`, `HostElicitationHandler.cs`, `CurrentToolCall.cs`, `Identity/McpAccessTokenHandler.cs`, `Policy/ToolPolicy.cs`
- the relevant clients in `src/Identity.API/Configuration/Config.cs`
- `.mcp.json` and `Directory.Packages.props`
- the test names in `McpAuthTests.cs` and `CancelOrderTests.cs`, and the bodies of the auth tests
- ADR-007 and the top of the README

Spec pages read on modelcontextprotocol.io: the specification overview (revision 2026-07-28), Client Features: Elicitation, and Basic: Authorization.

Not checked:
- I did not build or run anything. I did not confirm the exact `WWW-Authenticate` contents the SDK emits, or how SDK 2.4.0 maps per-request capabilities.
- I did not read the MRTR pattern page, the client-registration and security-considerations subpages, `ChatService`/`PolicyFunction`, the UI, or the eval scripts.
- I could not verify how much of the code the candidate wrote personally.

`````
