# Cold review r1: hiring-manager

- Tool: Claude Code subagent (opus). Date: 2026-12-22. Commit: c9cb558.
- Mode: fresh clone, kit hidden by sparse checkout.

`````text
## Summary
This is a fork of dotnet/eShop with about 23k added lines: an authenticated MCP server, an LLM chat host that checks tool calls against a policy and asks a person before destructive ones, RFC 8693 token exchange in Identity, a Node issue-to-PR agent pipeline, and honest experiment logs. The code is careful, security-minded and well tested. All the tests I ran pass (408).
Most of the code and prose was AI-written, and the README says so. What the candidate owns is the direction, the constraints and the judgment. The repo shows that only partly, so the interview has to test it.

## What the candidate built
Git history: every commit after upstream `913acea` (2026-10-15) is the candidate's (124 commits under two names), apart from dependabot. Additions by area: src ~7.6k lines, tests ~5.9k, tools ~2k, docs/.claude/eval ~6.7k. Upstream `src` is about 122k lines.
- **`src/eShop.Mcp`** (~1.3k lines): an ASP.NET Core MCP server.
  - Read tools use Dapper on a read-only Postgres role. Each query runs in a `SET TRANSACTION READ ONLY` transaction with a statement timeout, and row limits are enforced.
  - At startup a guard refuses to run if either connection could write.
  - It validates JWTs with the `eshop-mcp` audience and checks the `support` role on each tool. It publishes protected-resource metadata.
  - `cancel_order` asks the user through MRTR elicitation. The confirmation state is data-protected and bound to the order and the reason, and the order is re-checked before the cancel is sent.
- **`src/eShop.Assistant`** (~1.7k lines): a Microsoft.Extensions.AI chat host.
  - `PolicyFunction` wraps every tool: a role allowlist, an approval gate for destructive tools, audit logs, and caps on result size.
  - `ApprovalStore` binds each approval to user, conversation, tool call, tool and arguments. It is consumed once, and a timeout or a cancellation never counts as approval.
  - `HostElicitationHandler` answers the MCP server's confirmation only for the call the user approved.
  - Also: limits on tokens and steps, model timeouts, a per-user rate limit, strict CORS, and a scripted model mode for demos and tests.
- **`src/eShop.Assistant.UI`** (~4k lines): a React 19 SPA. Login is OIDC code flow with PKCE, and tokens are kept in memory only. It has an SSE parser and a confirmation card. Markdown is rendered without raw HTML or images, and a comment explains why.
- **Identity.API changes:**
  - `TokenExchangeGrantValidator`: a per-client allowlist of source audience and target scope. It nests `act` chains and fails closed on malformed or repeated `act` claims.
  - New clients (two confidential exchange clients, the SPA, a Claude Code public client with consent and one-time refresh tokens), role claims and a `support` user.
  - `McpResourceIndicatorMiddleware`, which strips the RFC 8707 `resource` parameter for that one client and URL.
- **Ordering.API:** a `CancelOrder` policy that requires the support role and the `orders` audience on delegated tokens (tokens with an `act` claim).
- **`tools/pipeline`:** a Node orchestrator for issue → spec → plan → up to 3 implement/test/review rounds → PR. The round limit and the escalation are plain code. It has 73 node tests.
- **Docs:** 9 ADRs, specs and plans, an experiment log E0–E14 that includes failures and data leakage it found in its own eval, and an AI-generated architecture map with `path:line` evidence.

## Strengths
1. **Real security engineering for agent tool use.** The model only proposes. Role, approval, binding to the exact call, single use, and fail-closed defaults are all enforced in code and pinned by tests: `ApprovalStore.cs`, `PolicyFunction.cs`, `HostElicitationHandler.cs`, `TokenExchangeGrantValidator.cs`, and `InjectionReplayTests.cs`, which replays a prompt injection through the whole host. This is the right threat model for applied AI.
2. **Strong, passing tests.** I ran them: eShop.Assistant.UnitTests 164/164, Identity.UnitTests 46/46, Ordering.UnitTests 52/52, eShop.AppHost.UnitTests 15/15, eShop.Mcp.FunctionalTests 58/58 (Docker, real Postgres), and the pipeline's node tests 73/73. The tests cover edge cases: timeouts racing answers, approvals for another user, malformed `act` claims, call-time role denial.
3. **Unusually honest engineering writing.** The README's "Known limits" names its own gaps: the third layer can be bypassed, the assistant was never run with a real model, CI review is broken, issue #4 escalated without a fix. The experiments report negative and pilot results with N=1 caveats. The candidate also disclosed AI authorship openly.

## Red flags
- **Medium:** the third layer of defence is easy to get around. `CancelOrderPolicy` applies only to tokens that carry `act`. Ordering.API (as upstream) checks neither the audience nor who owns the order, so any signed-in token, including the new SPA and Claude Code tokens, can call `PUT /api/orders/cancel` directly. This is documented, but it weakens the defence-in-depth story. See `src/Ordering.API/Extensions/CancelOrderPolicy.cs`.
- **Medium:** the core applied-AI feature was never run against a real LLM. It was verified only with scripted models, and how token usage is counted in a stream is unverified (README "Known limits"; `src/eShop.Assistant/Llm/DemoChatClient.cs`).
- **Medium:** little evidence of personal authorship.
  - The ADRs refer to the candidate in the third person ("Andrei decided…").
  - The ADR-007/008/009 "Why" sections were `<!-- Andrei writes this section -->` placeholders until one commit on the final day (`b5955f1`).
  - About 13k lines were committed in 3.5 hours on 2026-12-22.
  - See `docs/adr/0008-agent-pipeline.md`.
- **Low:** a protocol workaround. Identity strips the RFC 8707 `resource` parameter instead of binding the audience to it. It is tightly scoped to one client and URL, but it is a spec deviation to defend (`src/Identity.API/Services/McpResourceIndicatorMiddleware.cs`).
- **Low:** state is in memory and single-instance.
  - `ConversationStore` has no eviction across conversation IDs, so an authenticated user can grow memory by sending new IDs.
  - Approvals and conversations do not survive a restart or scale-out.
  - Its `GetOrCreate(sub, …)` ignores `sub`, and its ID logic is duplicated in `ChatEndpoints`.
  - See `src/eShop.Assistant/Chat/ConversationStore.cs`.
- **Low:** `ProfileService` sets `IssuedClaims` wholesale, so role claims go into every token type whatever the requested claims (this follows the upstream pattern). See `src/Identity.API/Services/ProfileService.cs`.
- **Low:** the MCP functional tests are not in `eShop.Web.slnf`, so the upstream CI never runs them, and AI PR review in CI is disabled. See `eShop.Web.slnf`.

## Questions for the candidate
1. Walk me through a cancel request from the SPA to Ordering.API: every token, its audience, and its `act` claim. Then: why can a Claude Code token still cancel any order, and what exactly would you change in Ordering to close that?
2. `ApprovalStore.WaitAsync` has to handle an approval that arrives at the same moment as the timeout, and a cancellation that arrives after an answer. What are the race conditions, and why is each outcome correct? What changes when you run two assistant replicas?
3. You never ran the assistant with a real model. What could break when you switch from the scripted client to Claude (parallel tool calls, usage reporting in the stream, refusals, malformed arguments)? How would you evaluate it before a release?
4. The ADR "Why" sections were placeholders until the last day. Pick one decision you overruled or changed against the agent's proposal: what did it propose, why did you disagree, and what evidence settled it? Examples: the subscription token in CI, the scripted mode as a first-class path, MRTR instead of stateful elicitation.
5. E10 found that your M0 baseline was leaking answers from `eval/` and `docs/`. How would you design an eval for agent changes that you trust enough to gate merges, and what N and grading would you use?

## Scores
- Fit for the role: 7. Strong applied-AI judgment (MCP, OAuth delegation, agent guardrails, evals) on a .NET/Aspire stack, but the hands-on .NET coding skill is unproven because agents wrote the code.
- Code quality: 8. Small focused types, clear fail-closed choices, explanatory comments, thorough and passing tests; minor leftovers such as unused parameters, duplicated ID logic and stores without eviction.
- Security: 7. A well-reasoned token exchange, approval binding and least-privilege database access, held back by the delegated-only cancel rule, a resource-parameter workaround and dev-grade upstream patterns that were left in place, all documented.
- Evidence of own work: 4. The candidate openly says agents wrote the code, and the only first-person reasoning was added on the final day; the decisions are plausible but not shown to be theirs.

## Verdict
**Hire signal: yes, conditional on the interview.**
- **Upstream:** the shop itself, about 122k lines in `src`, about 84% of the repository.
- **The candidate's additions:** about 23k lines (16%), none of them by other contributors.
- **AI-generated:** nearly all of those 23k lines, code, tests and docs alike. The candidate's README says so, and the history supports it: third-person ADRs, uniform prose, and very high commit throughput.
- **The candidate's own work:** the goals, the constraints and the sequencing, the choice and refereeing of experiments, and review and merge. The repo shows this only indirectly, through specs and plans, decisions recorded as "owner's decision", and the honest limits section.

The engineering is above average for a senior work sample. The security model for LLM tool use is genuinely good, and the candidate understands how to make agents produce reviewable, tested work. Raise it to strong yes if they can explain the token flow, the approval race conditions and the open bypass in their own words, without the repo in front of them. Drop it to no if they cannot.

## Confidence
**Medium.**

What I read and ran:
- **Read in full:** `README.md`; `src/eShop.Mcp/Program.cs`, `Tools/CancelOrderTool.cs` and `Data/ReadOnlyDb.cs`; `src/eShop.Assistant/Program.cs`, `Policy/PolicyFunction.cs`, `Policy/ToolPolicy.cs`, `Approvals/ApprovalStore.cs`, `Chat/ChatService.cs`, `Chat/ConversationStore.cs`, `Api/ChatEndpoints.cs`, `Tools/HostElicitationHandler.cs` and `Tools/CurrentToolCall.cs`; `src/Identity.API/Services/TokenExchangeGrantValidator.cs` and `Services/McpResourceIndicatorMiddleware.cs`; `src/Ordering.API/Extensions/CancelOrderPolicy.cs`; `tools/pipeline/lib/loop.mjs`; `.mcp.json`; `.github/workflows/claude-code-review.yml`.
- **Read in part:** the diffs of `Identity.API` (`Config.cs`, `ProfileService.cs`, `Program.cs`) and of the Ordering API; `OrderTools.cs` (grep); `InjectionReplayTests.cs`; the E10 section of `docs/experiments.md`; ADR-009's Why section; the UI's `auth.ts` and `Markdown.tsx` (grep).
- **Git history:** authors, dates and diffstats from upstream `913acea` to HEAD, plus commit `b5955f1`.
- **Tests:** I ran the five .NET test projects and the pipeline node tests listed under Strengths.

What I could not check:
- The UI's vitest suite: `node_modules` is not installed, and I did not install packages.
- The full `dotnet test --solution eShop.Web.slnf` and the E2E tests.
- The app running under Aspire, or any real-model or interactive Claude Code sign-in.
- Most of the UI components, the rest of the pipeline, the `.claude/` hooks and most docs, which I skimmed or skipped.
- Whether experiment numbers match raw logs.
- How much the candidate personally steered the work, beyond what the commits and docs show.

`````
