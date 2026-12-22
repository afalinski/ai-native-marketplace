# Cold review r2: hiring-manager

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: 5fa08e3.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
This is a fork of dotnet/eShop. On top of it the candidate added about 29k lines (151 commits, 2026-11-12 to 2026-12-22): a custom MCP server with OAuth, a chat assistant with a tool policy and human approvals, RFC 8693 token exchange, and an issue-to-PR agent pipeline. The README says AI agents wrote most of the code. The security design is well thought out and the tests are thorough; I ran them and all 533 pass. Nobody has run it end to end with a real model yet.

## What the candidate built
- `src/eShop.Mcp`: an MCP server over HTTP. It has five read tools (catalog, orders, stuck orders, buyer summary), resources, prompts, and one destructive tool, `cancel_order`. Tokens are bound to the server's own URL (RFC 8707), and some tools need a role (`[Authorize(Roles = support)]`). At startup a guard (`ReadOnlyRoleGuard.cs`) checks Postgres and refuses to start if the database role can write anywhere. Cancelling asks the user to confirm (MRTR elicitation). The confirmation is signed, time-limited, tied to the caller and the order, and usable once (`CancelConfirmation.cs`).
- `src/eShop.Assistant`: an ASP.NET host built on Microsoft.Extensions.AI. A `PolicyFunction` wraps every tool and handles the role allowlist, the approval gate, previews of destructive calls, audit logging and the result-size cap. Around the model sit a per-user rate limit, a strict CORS origin check, budget and timeout wrappers, and a scripted model client for running without an API key. Approvals are bound to the user, the conversation and the tool call (`ApprovalStore.cs`).
- `src/eShop.Assistant.UI`: a React SPA. It signs in with OIDC code flow plus PKCE and keeps the token in memory only (`auth.ts`).
- Identity.API: a new RFC 8693 token-exchange grant (`TokenExchangeGrantValidator.cs`). It allows exchange per client, checks the audience and scope, and nests `act` claims. Also new clients, role claims and a support user that is seeded in Development only.
- Ordering.API: a `CancelOrder` authorization policy. It checks the audience, which upstream does not, and requires the `support` role for delegated tokens.
- `tools/pipeline` (Node): agent roles orchestrated with a round limit, escalation and gates. 104 node tests.
- Agent configuration and records: `.claude/` (rules, hooks, skills, agents), ADR-001 to ADR-009, `docs/experiments.md` (E0–E14, failed runs included), and an architecture map with file:line evidence.

## Strengths
1. The safety design is layered and enforced in code, not in the prompt. The model only proposes a call. The host's policy decides, the MCP server checks role and confirmation again, and Ordering checks the audience and role a third time. The edge cases are handled with care: an order whose status changes after approval gets a new question, a timeout reports "outcome unknown", a PUT is never retried, and the MCP server refuses to start without a read-only role.
2. The tests are real and they pass. I ran them myself: Assistant unit 219, Identity unit 52, AppHost unit 17, Ordering unit 56, MCP functional 85 (Docker, Testcontainers) and pipeline/hooks 104, all green. `dotnet build eShop.Web.slnf` gives 0 errors. The tests cover the boundaries that matter: auth, audience, tool metadata, approval binding, and the Anthropic adapter over a fake transport.
3. The documentation is unusually candid. It discloses that AI wrote most of the code, names what was never run (no live model run, the manual MCP demo is pending), and records known holes such as the missing ownership check in Ordering (`docs/adr/0009-eshop-assistant.md:68`). Each claim I checked against the code held: the audience check, the act claim, the Development-only seed, and the support role on the tools.

## Red flags
- medium: none of the applied-AI work has been run with a real model. The README says "Verified by tests and in scripted mode, not with a real model", and commit f7c5b9e says the manual MCP demo has not been run. So how prompts, tool descriptions and injection defences behave against a live LLM is unproven. The 3b row of the experiments table says "none yet". (`README.md`, `docs/experiments.md`)
- medium: it is hard to separate the candidate's own engineering from what the agents produced. About 29k lines landed in roughly seven working days, 65 of the commits on a single day (2026-12-22, "Review R1" fix rounds). The candidate says agents wrote most of the code. `docs/owner-decisions.md` says even the ADR "Why" sections were drafted by Claude. It also names a "cold review kit" for AI reviewer personas in `eval/repo-review/`. Those files are in git but excluded from this checkout by sparse-checkout, so the repo was partly tuned to pass AI review. (`docs/owner-decisions.md`)
- medium: a customer can cancel another buyer's order. The new policy lets any plain token with `aud=orders` through, and Ordering, as upstream, never checks who owns the order. This is documented, but it was left in place while the cancel path was being hardened. (`src/Ordering.API/Extensions/CancelOrderPolicy.cs`)
- low: security-relevant state lives only in memory: approvals, conversations, used confirmation ids, and Data Protection keys left at their default. The comment admits this is for a single instance. A restart or a second replica breaks the replay protection or the confirmations. (`src/eShop.Mcp/Tools/CancelConfirmation.cs`)
- low: the build shows 71 warnings, many of them xUnit1051 in the new test project. (`tests/eShop.Mcp.FunctionalTests/McpAuthTests.cs`)
- low: comments are heavy and narrative, docs are very long, and both code and prose share one uniform style. That points to generated text, and it adds reading cost. (`src/eShop.Assistant/Policy/PolicyFunction.cs`)

## Questions for the candidate
1. Walk me through one `cancel_order` call from the SPA to Ordering.API. List every token, its audience and its `act` claim, and say which component would stop a prompt-injected cancel at each hop. Why exchange the token at both hops instead of forwarding the user's token?
2. `CancelConfirmation` keeps the ids of used confirmations in a `ConcurrentDictionary` and uses default Data Protection keys. What breaks with two replicas or after a restart? How would you fix it, and what would it cost?
3. Your policy lets any plain `orders` token cancel any order. Why didn't you add an ownership check while you were already in that code? What would the check look like, given that the command handler takes only an order number?
4. You have never run the assistant against a real model. What do you expect to go wrong first (tool selection, argument formats, refusals, prompt injection via catalog text)? How would you measure it: what eval, what metrics, what budget?
5. Name one design decision in this repo where you overruled the agent and the agent was technically right, and one where your call was clearly better. Pick a specific line of code you would defend without the agent's help.

## Scores
- Fit for the role: 8 — this is exactly senior .NET plus applied AI work (MCP, Microsoft.Extensions.AI, OAuth delegation, agent orchestration), but it has not been tried with a live model.
- Code quality: 8 — the code is cohesive, fails closed, avoids races, uses TimeProvider for testability and has strong tests; the minuses are verbose comments and build warnings.
- Security: 7 — the auth design is thought through and well above average (RFC 8707/8693, bound single-use confirmations, read-only role guard, in-memory SPA token), but the ownership hole stays open and replay state is single-instance only.
- Evidence of own work: 5 — the commits, ADRs and the owner-decisions page show the candidate directing the work, but agents wrote most of the code and some of the reasoning text, so their personal skill can only be judged in an interview.

## Verdict
Hire signal: **yes**, pending a technical interview.

Quality: architecture, security and tests are clearly senior grade, and the claims I checked against the code held.

Origin: the shop itself (all services except the changes listed above) is upstream dotnet/eShop. The candidate's additions are roughly 20k lines in `src` and `tests` plus about 9k lines of docs, configuration and tooling. Of the 500 commits, about 151 are the candidate's.

AI share: most of that code, and much of the prose, reads as AI-generated, and the candidate says so openly. What the candidate clearly owns is the direction: the design choices, the scope cuts, the experiments with recorded failures, and the review-and-fix loop.

The hire rests on whether they can explain and defend the token flow and the confirmation binding without their tools. If they can, this is a strong applied-AI engineer. If they can't, it becomes a "no".

## Confidence
Medium-high.

What I read:
- README.md, CLAUDE.md, `docs/owner-decisions.md`, and the "Why" and limits sections of ADR-009
- `src/eShop.Mcp/Program.cs`, `CancelOrderTool.cs`, `CancelConfirmation.cs`, `ReadOnlyRoleGuard.cs`, and the tool attributes in `OrderTools.cs` and `CatalogTools.cs`
- `src/eShop.Assistant/Program.cs`, `Api/ChatEndpoints.cs`, `Policy/PolicyFunction.cs`, `Approvals/ApprovalStore.cs`
- Identity `TokenExchangeGrantValidator.cs`, `TokenExchangeRules.cs` and the `Config.cs` diff
- Ordering `CancelOrderPolicy.cs` and the `OrdersApi.cs` diff
- a grep of the SPA's `auth.ts`
- the git history: authors, dates, diffstat against the first candidate commit

What I ran:
- `dotnet build eShop.Web.slnf`: 0 errors, 71 warnings.
- `dotnet test` on Assistant unit (219), Identity unit (52), AppHost unit (17), Ordering unit (56) and Mcp functional (85, Docker), plus `node --test` on the pipeline and hooks (104). All passed.
- The build regenerated the two Catalog OpenAPI JSON files, a known artifact; I restored them, so no tracked files changed.

What I did not check:
- the UI tests (not run; `node_modules` is not installed)
- the whole `tools/pipeline` code and the experiment numbers (not audited)
- the other functional suites
- a live run of the app or of any model
- the contents of `eval/repo-review/` (excluded from the checkout)

`````
