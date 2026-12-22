# Cold review r3: recruiter

- Tool: Claude Code subagent (sonnet). Date: 2026-12-22. Commit: 451cf69.
- Mode: link only (web pages).

`````text
## Summary
The candidate added a real MCP server, an AI chat assistant and an automated coding workflow to Microsoft's public sample online shop.
The work is strongly relevant to your role, but the candidate says AI agents wrote most of the code.
Fit: 8 out of 10. Invite them, and use the interview to check what they understand themselves.

## What the candidate built
The base shop is **not** theirs. It is a copy (a "fork") of Microsoft's public sample `dotnet/eShop`. The additions are:

- **An MCP server** (`src/eShop.Mcp`). MCP is a standard way to give an AI assistant access to a company's systems. This one lets the AI look up products and orders, and cancel an order only after a person confirms.
- **A chat assistant** (`src/eShop.Assistant`, `src/eShop.Assistant.UI`). The AI suggests actions, while ordinary program code checks who the user is and asks for approval before changes.
- **Sign-in handling for the assistant** (`src/Identity.API/Services/TokenExchangeGrantValidator.cs`), so the shop's services know which user the AI is acting for.
- **An automated coding workflow** (`tools/pipeline`). Several AI agents take a task from description to a proposed code change, with tests, a limit of three attempts and human approval.
- **Safety rules for the AI agents** (`.claude/`, `CLAUDE.md`).
- **Written records**: design decisions and experiments with measured results (`docs/`).

"Built" here means directed and approved. The README says Claude Code (an AI coding tool) wrote most of the code, and that the candidate set the goals, made design decisions, approved the plans, and reviewed and merged the changes.

## Strengths
1. **Directly on topic.** The work covers MCP, several cooperating AI agents, human approval of risky actions, and attempts to trick the AI with planted text.
2. **Safety is designed in.** The AI cannot cancel an order on its own say-so, the MCP server's database access is read-only, and users only get the actions their role allows.
3. **Unusually honest reporting.** Failed runs, small sample sizes and untested parts are written down, including a coding task the agents gave up on after three attempts (`docs/experiments.md`).

## Red flags
- **Medium: the candidate's own coding skill is not shown.** AI wrote most of the code. The "why" explanations in three design records were also drafted by AI and then approved by the candidate. GitHub shows no written review comments on the two large changes I opened. (`README.md`, `docs/owner-decisions.md`, pull requests #10 and #12)
- **Medium: the chat assistant has never run with a real AI model.** It was tested only with scripted, pre-written model replies, so its real behaviour is unknown. (`README.md`)
- **Medium: the coding workflow runs AI-written code directly on the computer.** Its builds and tests are not sealed off in an isolated environment. (`tools/pipeline/lib/testrun.mjs`)
- **Medium: the experiment notes say a key safety step was not checked by hand.** The on-screen confirmation in the AI coding tool was tested automatically, and the notes say the human check was still pending. (`docs/experiments.md`)
- **Low: the measurements are very thin.** The main tool comparison was run once, with 10 questions the project wrote itself. Of two live coding-workflow runs, one succeeded and one did not. (`docs/experiments.md`, `docs/metrics.md`)
- **Low: the shop still has security gaps inherited from the original sample.** For example, anyone with ordinary order access can read any order. The candidate states this openly. (`README.md`)
- **Low: the protection against reusing a confirmation is forgotten if the server restarts.** It is kept only in memory, for a five-minute window. (`src/eShop.Mcp/Tools/CancelConfirmation.cs`)

## Questions for the candidate
1. Pick one part of the MCP server and explain, without notes, what happens from the moment the AI asks to cancel an order until it is cancelled.
2. Which decisions did you make against the AI's suggestion, and what would have gone wrong otherwise?
3. Tell me about a mistake the AI made that you found yourself. How did you find it?
4. The assistant has not been run with a real model. What do you expect to break when you do, and how would you test it?
5. Your coding workflow gave up on one of its tasks. Why, and what would you change?

## Scores
- **Fit for the role: 8.** The project is squarely about MCP and AI agents, though it is a demonstration and not a system with real users.
- **Code quality: 7.** The parts I sampled are organised and come with tests and passing recent automated checks, but I could not review the code line by line or run it.
- **Security: 7.** The safety design for the new parts is thoughtful and its limits are stated, with the gaps listed above still open.
- **Evidence of own work: 4.** The candidate's direction and decisions are documented, mostly by the project itself, but there is little independent proof of hands-on work.

## Verdict
**What they built:** AI-related additions (MCP server, chat assistant, agent workflow, safety rules) on top of someone else's sample shop, mostly by directing AI tools.

**How strong for this role:** Strong for a role about MCP and agentic AI. It is not evidence that the candidate can write this code unaided. If your role needs that, test it separately.

**Red flags:** No serious ones that I found, and no sign of hiding AI use. The main open question is how deeply the candidate understands the work.

**Fit score: 8 out of 10.**

**Invite them? Yes.** Have an engineer in the interview, and ask the candidate to walk through the code and make a small change live.

One thing to know: the repository contains a kit for having AI reviewers, including a "recruiter" one, judge the project (`eval/repo-review/`). The candidate says so openly. It does mean the presentation was polished with reviews like this one in mind.

## Confidence
**Medium.**

**What I read,** on the `ai-workflow` branch unless noted:
- The repository front page and `README.md` (also the `main` branch README, which is still the original sample's).
- `docs/experiments.md`, `docs/metrics.md`, `docs/owner-decisions.md`.
- `src/eShop.Mcp`: folder, its README summary, `Program.cs`, `Tools/CancelOrderTool.cs`, `Tools/CancelConfirmation.cs`.
- `src/eShop.Assistant`: folders, `Policy/ToolPolicy.cs`, `Policy/PolicyFunction.cs`.
- `TokenExchangeGrantValidator.cs`.
- `tools/pipeline`: folder, `pipeline.mjs`, `lib/claude.mjs`, `lib/build.mjs`, `lib/testrun.mjs`.
- Folder listings for `docs`, `tests`, `eval/repo-review` and `Identity.API`.
- The pull request list, pull requests #10 and #12, the latest page of commits and of automated check runs, and both GitHub profiles with the candidate's name (commits come from two accounts, `afalinski` and `fe-korben-dallas`).

**What I could not check:**
- I did not run the code or the tests.
- I read pages through a web tool that summarizes them, so I did not see most code word for word.
- Older commits did not load, and one page I tried (the design record ADR-009) was not found at the address I guessed.
- I did not read the design records, the test code or the web screen's code.
- I cannot verify who typed or reviewed what.
- This was not a fully blind review: my session had been preloaded with some local notes and messages about this project. I did not use them as evidence.

`````
