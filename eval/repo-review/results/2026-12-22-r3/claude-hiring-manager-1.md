# Cold review r3: hiring-manager

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 451cf69.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
This is a fork of dotnet/eShop. On top of it, the candidate added a secured MCP server, a chat assistant that uses token exchange and human approvals, an agent pipeline and measured experiments. The engineering is careful and the security thinking is above average. All 410 tests I ran passed.
The README says openly that AI agents wrote most of the code. The git history and the code style agree with that. Coding skill can't be judged from this repo; design judgment can, in part.
Signal: **yes**, provided the interview confirms the candidate owns the design and can reason about the code without the agents.

## What the candidate built
(Measured against upstream: `git diff 48cb4be^ HEAD` shows 304 files changed and about 30k lines added. Roughly 3.9k lines are production C#, 7.7k are test C#, about 6k are JS/TS/CSS for the UI and the pipeline, and about 6k are docs/eval. Everything else in the repo is upstream eShop.)
- `src/eShop.Mcp`: an ASP.NET Core MCP server with 5 read tools and one destructive tool, `cancel_order`.
  - Authentication: JWT tokens bound to the server's own URL (RFC 8707), MCP resource metadata, and role checks on each tool (`[Authorize(Roles="support")]`).
  - Data access: read-only Postgres connections. Every query runs in a `READ ONLY` transaction with a `statement_timeout`, and on startup `ReadOnlyRoleGuard` refuses to run if the database role has any write rights.
  - Cancellation: the user confirms through MRTR elicitation. The confirmation state is protected with DataProtection, signed, limited in time, tied to one caller and usable once (`CancelConfirmation.cs`). The order status is checked again before the cancel is sent.
- `src/eShop.Assistant` with a React UI (`src/eShop.Assistant.UI`): a chat host built on `Microsoft.Extensions.AI`.
  - Each role has an allowlist of tools, wrapped in `PolicyFunction`.
  - Destructive calls go through an approval store. Before the user approves, a preview card shows the order.
  - Spending is capped per turn: a token budget, a limit on model calls and timeouts.
  - Messages are rate-limited per user, CORS is restricted, and a scripted model mode allows a demo without an API key.
- `src/Identity.API`: an RFC 8693 token-exchange grant validator that builds a chain of `act` claims. It also adds new clients: confidential exchange clients, a PKCE SPA client, and a pre-registered PKCE client for Claude Code with consent required. Roles are now issued as claims, and a `support` user is seeded in Development only.
- `src/Ordering.API`:
  - Token audience validation turned back on, so only tokens issued for Ordering (`aud=orders`) are accepted.
  - A `CancelOrder` policy (a delegated token needs the `support` role), plus a check in the endpoint that only the buyer or support can cancel.
  - A `ShipOrder` policy that refuses delegated tokens.
  - A log line that no longer dumps the whole request.
- `tools/pipeline`: about 2.2k lines of Node code for an issue-to-PR orchestrator with analyst, planner, implementer, reviewer and docs-writer roles. The round limit and the escalation are plain code, and the pipeline has its own unit tests.
- `.claude/` agents, rules, hooks and skills; `CLAUDE.md`; 9 ADRs; `docs/experiments.md` (E0–E14, including the ones that failed); an architecture map of the upstream system with file:line evidence; and `docs/owner-decisions.md`.
- Tests: 166 MSTest/xUnit test attributes in the Assistant unit tests, 41 in Identity, 75 in the MCP functional tests (Testcontainers/Postgres) and 12 in the AppHost tests.

## Strengths
1. **Security engineering with real depth, and visible in the code.** Several layers back each other up:
   - tokens bound to the canonical server URL (RFC 8707);
   - token exchange on both hops instead of forwarding the user's token;
   - a defence-in-depth audience check in `CancelOrderPolicy`;
   - a fail-closed startup when `Identity:Url` or `Mcp:ResourceUrl` is missing, or when the database role can write;
   - a confirmation that cannot be replayed and is tied to the caller;
   - no retries on non-idempotent PUTs or token exchanges;
   - `subject_token` filtered out of the IdentityServer logs.

   This goes clearly beyond the usual "LLM calls an API" demo.
2. **Tests are broad and they pass.** I ran:
   - Assistant unit tests: 224 passed;
   - Identity unit tests: 52 passed;
   - AppHost unit tests: 17 passed;
   - eShop.Mcp functional tests against real Postgres containers: 91 passed;
   - Ordering functional tests: 26 passed.

   That is 410 tests, 0 failures. The tests cover the unhappy paths: replayed confirmations, a status that changes between question and answer, wrong audiences, delegated tokens trying to ship an order, and a contract test of the Anthropic adapter over a fake transport.
3. **Honest and measurable engineering process.**
   - Experiments record numbers and failures (E14: CI review blocked by an upstream bug).
   - The README's "Known limits" states plainly what was never done: no run with a real model, and Ordering gaps left as upstream left them.
   - The authorship split is stated up front, and `owner-decisions.md` lists where the candidate overrode the agents.

   For a role in applied AI, this experimental discipline is the most relevant signal.

## Red flags
- **medium**: The MCP server reads the Ordering and Catalog databases directly with hand-written SQL over EF table names. It skips Ordering.API, its authorization and its schema ownership: any `support` token can read every order. A schema change in Ordering would break the tools at runtime, not at build time. — `src/eShop.Mcp/Tools/OrderTools.cs`
- **medium**: Each chat request builds a new `HttpClientHandler`, `HttpClient` and MCP session (initialize handshake, tool listing) instead of using `IHttpClientFactory` or a pooled client. That costs latency and sockets under load. — `src/eShop.Assistant/Tools/McpToolSource.cs`
- **medium**: The host decides whether to answer the server's confirmation by reading an `AsyncLocal` (`CurrentToolCall`). This only works if the MCP SDK calls the elicitation handler on the same async flow as the tool call, which is an SDK implementation detail. An SDK upgrade could silently break approvals: they would fail closed (decline), but the feature would stop working. — `src/eShop.Assistant/Tools/CurrentToolCall.cs`
- **medium**: All security-relevant state lives in process memory: approvals, redeemed confirmation ids, conversations and rate-limit windows. DataProtection uses default key storage. So it runs as a single instance only, and a restart drops pending approvals. This is documented, but nothing protects against scaling it out. — `src/eShop.Mcp/Tools/CancelConfirmation.cs`, `src/eShop.Assistant/Approvals/ApprovalStore.cs`
- **medium**: Ordering.API's upstream authorization gaps remain:
  - any `orders` token can `GET` any order;
  - `POST /api/orders` takes the user id from the body;
  - any user token can ship any order.

  They are disclosed in the README but not fixed, although the candidate was already changing this exact file. — `src/Ordering.API/Apis/OrdersApi.cs`
- **medium**: Own authorship is hard to verify.
  - 78 of 156 candidate commits landed on a single day (2026-12-22), many titled "Review R1/R2: …".
  - Code comments and docs share one uniform, agent-like prose style.
  - `owner-decisions.md` says the ADR "Why" sections were drafted by Claude.
  - A cold-review kit with reviewer personas, `eval/repo-review/`, is in the history; it was excluded from this checkout by sparse-checkout, and I did not read it.

  The repo is partly tuned to pass AI review. — `docs/owner-decisions.md`
- **low**: The assistant was never run against a real LLM. The only proof is scripted mode plus an adapter contract test, so the core "applied AI" claim has not been exercised end to end. — `README.md` (Known limits)
- **low**: Some code is over-defensive and verbose, typical of agent output. For example, `HasAudience` hand-parses JSON-array `aud` claims after JwtBearer has already validated the audience, and long explanatory comments sit on nearly every block. — `src/Ordering.API/Extensions/CancelOrderPolicy.cs`
- **low**: Build hygiene: the MCP functional tests emit CS8632 nullable warnings, and building regenerates tracked OpenAPI JSON files (an upstream quirk). — `tests/eShop.Mcp.FunctionalTests/CancelOrderTests.cs`
- **low**: The AI review job in CI does not work. It is now manual-dispatch only and documented as such. — `.github/workflows/claude-code-review.yml`

## Questions for the candidate
1. `CancelOrderTool` relies on MRTR elicitation, and the assistant answers that elicitation automatically when an approval exists (`HostElicitationHandler`). Walk me through why the confirmation is tied to `sub`, `client_id`, order, reason and status. What attack does each field stop? What would break if the host and the MCP server ran as 3 replicas behind a load balancer?
2. You chose to let eShop.Mcp read Ordering's database directly instead of calling Ordering.API. Defend that choice against a microservices purist. What would you change before a second team owns the Ordering schema?
3. In `TokenExchangeGrantValidator`, how do the `act` chain and the per-client rules (`TokenExchangeRules`) prevent a confused-deputy attack? Could a token obtained by the Claude Code client be exchanged for an `orders` token? Show me where that is decided.
4. Pick one place where an agent produced code you rejected or rewrote by hand, show the diff or commit, and explain what was wrong. Separately: the `AsyncLocal` handoff in `CurrentToolCall`. Who designed it, and how would you make it independent of SDK internals?
5. The assistant was never run with a real model. What failure modes do you expect from Sonnet in this loop: a malformed `order_id`, repeated tool calls, a prompt injection through `buyerName`? Which layer stops each one, and which of your experiments (E9, E11) actually measured that?

## Scores
- Fit for the role: 7 — Shows real applied-AI knowledge (MCP auth spec, elicitation, token exchange, agent pipelines, measured experiments) on a .NET 10/Aspire stack, but hands-on .NET authorship is unproven.
- Code quality: 8 — The code is consistent, layered, testable (`TimeProvider`, interfaces, fakes) and well tested, though verbose and over-defensive in places, with a few lifecycle and design shortcuts (per-request MCP client, raw SQL over another service's DB).
- Security: 7 — Strong design (audience binding, token exchange, fail-closed startup, single-use bound confirmations, read-only DB guard), held back by state that works on a single instance only and Ordering gaps that are disclosed but not fixed.
- Evidence of own work: 4 — The candidate says agents wrote most of the code, and the commit cadence and style agree; their own contribution (direction, decisions, review) is plausible and documented but can't be verified from the repo.

## Verdict
**Hire signal: yes**, on condition of a live technical interview.

This repo is not proof that the candidate writes senior-level C# by hand. The code is largely AI-generated, which the candidate states, and well over 90% of the repo by volume is upstream dotnet/eShop. What it does show is the skill this role is about: steering AI agents to produce a coherent, secure, well-tested system, then documenting decisions, limits and failed experiments honestly.

The security design is sound, and the 410 tests I ran (unit plus Docker functional) all pass. If the candidate can defend the MCP/OAuth design, the database-access trade-off and the concurrency and scale-out limits without notes (questions 1–4), move to strong consideration. If they can't explain their own security model, it is a no.

## Confidence
**Medium.**

What I read:
- `README.md`, `docs/owner-decisions.md`, and the Why section of ADR-009;
- skimmed `docs/experiments.md`;
- in full: `src/eShop.Mcp/Program.cs`, `Tools/CancelOrderTool.cs`, `Tools/CancelConfirmation.cs`, `Tools/OrderTools.cs`, `Data/ReadOnlyDb.cs`, `Data/ReadOnlyRoleGuard.cs`;
- in full: `src/eShop.Assistant/Program.cs`, `Policy/PolicyFunction.cs`, `Policy/ToolPolicy.cs`, `Api/ChatEndpoints.cs`, `Approvals/ApprovalStore.cs`, `Tools/HostElicitationHandler.cs`, `Tools/CurrentToolCall.cs`, `Tools/McpToolSource.cs`, `Identity/McpTokenExchanger.cs`, `Identity/McpAccessTokenHandler.cs`, `Chat/ChatService.cs`, `appsettings.json`;
- in full: `src/Identity.API/Services/TokenExchangeGrantValidator.cs`, `TokenExchangeRules.cs`;
- the upstream diffs of Identity's `Config.cs`, `UsersSeed.cs`, `Program.cs` and `ProfileService.cs`;
- the upstream diffs of Ordering's `OrdersApi.cs`, `Extensions.cs` and `OrderQueries.cs`, plus `CancelOrderPolicy.cs` and `ShipOrderPolicy.cs` in full.

Git history I checked: authors, dates, commit counts, co-author trailers, and diff stats against the first candidate commit.

Tests I ran, all passing:
- Assistant unit tests: 224;
- Identity unit tests: 52;
- AppHost unit tests: 17;
- eShop.Mcp functional tests: 91;
- Ordering functional tests: 26.

The build regenerated the two tracked Catalog OpenAPI files; I restored them, so the working tree is clean.

What I did not read or run:
- the React UI code and its tests;
- the pipeline's Node code and tests, beyond file lists;
- `.claude/` hooks and rules;
- most of the test code itself;
- the full solution test run;
- the app end to end (`aspire run`);
- `eval/repo-review/`, which is excluded from this checkout by sparse-checkout.

The AI-authorship estimate rests on the candidate's own statement plus commit cadence and style. No detector was used.

`````
