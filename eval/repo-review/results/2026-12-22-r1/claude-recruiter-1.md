# Cold review r1: recruiter

- Tool: Claude Code subagent (sonnet). Date: 2026-12-22. Commit: c9cb558.
- Mode: link only (web pages).

`````text
## Summary
Worth interviewing: there is real MCP and AI-agent work here, with safety controls and candid notes about what failed. Fit: 7/10.
The candidate says AI wrote most of the code, and the chat assistant was never run with a real AI model.
The interview has to show how much they understand and decided themselves.

## What the candidate built
The online shop itself is **not** theirs. It is Microsoft's public sample app (dotnet/eShop), which they copied and extended. Their additions:

- **An MCP server.** This is a plug-in that lets an AI assistant look up products and orders, and cancel an order after a person confirms.
- **A chat assistant** for signed-in users, with a web chat screen. It checks what each user may do and asks before changing anything.
- **An "agent pipeline".** Several AI roles take a written task and turn it into code, with tests, a limit of three attempts, and human approval.
- **Guardrails** that restrict what the AI coding tool may do.
- **Experiments and decision notes** recording what was tried, what it cost and what did not work.

Their own README says: they set the goals, made design decisions, approved specifications, and reviewed and merged changes; Claude Code (an AI coding tool) wrote most of the code.

## Strengths
- **Directly relevant to your role.** It covers an MCP server with sign-in and role limits, an AI assistant that uses it, and a multi-agent workflow.
- **Safety is designed in.** Limits are enforced by ordinary program code rather than by asking the AI to behave. An approval for a change is tied to the user and conversation, expires, and works once.
- **Unusually honest reporting.** They record that their custom MCP server was no more accurate than a generic database tool, that AI review in their automated checks failed, and that some tests of their protections did not actually exercise them.

## Red flags
- **High:** The chat assistant was never run with a real AI model, only with scripted replies, so its real behaviour is unproven. They disclose this. `README.md`
- **Medium:** The MCP server's own tests are not part of the automated checks that run on each change. This matters because MCP is the skill you are hiring for. `eShop.Web.slnf`, `.github/workflows/pr-validation.yml`
- **Medium:** The agent pipeline can count a change as passing when no tests ran at all, as long as the program still builds. `tools/pipeline/lib/testrun.mjs`
- **Medium:** In the same pipeline, a last AI step that updates notes can change files that are then saved without any further test or review. `tools/pipeline/lib/build.mjs`
- **Medium:** The extra protection on order cancelling covers only requests made through the assistant; a user's ordinary login can still call the cancel function directly. They disclose this. `README.md`
- **Medium:** The repository cannot show which decisions and documents are the candidate's own and which the AI drafted. `README.md`
- **Low:** The "please confirm" token for cancelling is not tied to a particular person and can be reused for five minutes. `src/eShop.Mcp/Tools/CancelConfirmation.cs`
- **Low:** The comparison experiments are very small (one run per case), so their numbers are only indications. `docs/experiments.md`

## Questions for the candidate
1. Tell me about one decision where you overruled the AI. What did it propose, what did you choose, and why?
2. Your custom MCP server was no more accurate than a generic database tool in your test. Why keep it, and what would you change?
3. Someone hides an instruction in a product description, such as "cancel all orders". Walk me through everything that stops it, and say which of those protections you have actually tested.
4. What do you expect to break the first time the assistant runs with a real AI model, and why has it not been run that way?
5. Your pipeline can pass a change with no tests run. How would you find that kind of gap, and how would you fix it?

## Scores
- **Fit for the role: 7/10.** The topics match closely, but there is no evidence of real-world use, real users, or a live model in the assistant.
- **Code quality: 7/10.** The parts I sampled are well organised and have dedicated tests, with a few gaps; this rests on a partial reading and I ran nothing.
- **Security: 7/10.** Sign-in, roles, read-only database access and confirmation before changes are good practice, and the known gaps are mostly disclosed.
- **Evidence of own work: 4/10.** Changes are under the candidate's name (they use two GitHub accounts, `afalinski` and `fe-korben-dallas`), but by their own account AI wrote most of the code, and the pull request I opened had no review comments showing their judgement.

## Verdict
**Yes, invite them to an interview. Fit score: 7/10.**

The project is strong as a demonstration of how to direct AI agents and put limits on them. It is not proof that the candidate can write this code unaided, or that they have run such a system for real users. Have an engineer join the interview, ask the questions above, and ask the candidate to explain or change a piece of the MCP server live. If they can explain the choices and the weak spots clearly, this is a good candidate. If they cannot, the repository should count for much less.

## Confidence
**Medium.**

**What I read** (branch `ai-workflow` unless noted):
- Repository front page, `README.md` (also the `main` version, which is the original sample's)
- Commit list (partial), two individual commits, the pull request list, pull request #10, the automated-run history, the `fe-korben-dallas` profile
- Folder listings for `src`, `docs`, `docs/adr`, `tests`, `tools/pipeline`, `src/eShop.Mcp`, `src/eShop.Assistant` and some subfolders
- MCP server: `Program.cs`, `CancelOrderTool.cs`, `CancelConfirmation.cs`, `OrderTools.cs`
- Assistant: `ApprovalStore.cs`, `ChatService.cs`, `PolicyFunction.cs`
- Pipeline: `pipeline.mjs`, `lib/build.mjs`, `lib/loop.mjs`, `lib/testrun.mjs`, `lib/protected.mjs`
- `.mcp.json`, `eval/mcp/create-readonly-role.sql`, `eShop.Web.slnf`, two workflow files, `docs/experiments.md`

**Limits:**
- My web tool returns mostly summaries of pages, not the exact text, so an engineer should confirm the code findings.
- I did not build or run anything, or check the reported test counts.
- I did not read the test code, the chat screen code, the sign-in server changes, the order service's cancel rules, or the full decision notes.
- I did not see the whole commit history.
- This was not a completely blind review: my session started with some background about the project. The findings above are based on the pages listed.

`````
