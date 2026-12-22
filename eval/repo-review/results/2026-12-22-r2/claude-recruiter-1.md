# Cold review r2: recruiter

- Tool: Claude Code subagent (sonnet). Date: 2026-12-22. Commit: 5fa08e3.
- Mode: link only (web pages).

`````text
## Summary
The candidate took Microsoft's sample online shop (eShop) and added an MCP server, a chat assistant and an AI-agent workflow around it; the shop itself is not their work.
The MCP and agent work is directly relevant and unusually open about its limits, but AI agents wrote most of the code and the assistant has never run with a real Claude model.
Fit 8/10: invite them, and use the interview to check how much they understand themselves.

## What the candidate built
"Built" here means directed: the README says AI agents (Claude Code) wrote most of the code, while the candidate set goals, made design decisions, approved plans, merged changes and ran experiments.

- **An MCP server** (a plug that lets an AI assistant use the shop's data and actions). It has five look-up tools and one action, cancelling an order, which needs a person to say yes. It also requires sign-in.
- **A chat assistant** with a web screen. The AI only proposes an action; the program checks the user's role and asks the person before changing anything.
- **An agent pipeline** that takes a task description and produces a proposed code change, with a limit of three attempts before it hands back to a human.
- **Safety rules** for the AI agents, plus tests of attacks where hidden instructions are planted in data ("prompt injection").
- **Written records**: experiments, design decisions and a map of the existing system.
- **Not theirs:** the online shop application underneath (the project is a copy, or "fork", of Microsoft's public sample).

## Strengths
- **Real MCP depth, beyond a tutorial.** It covers sign-in, user roles, passing a narrower access pass to the ordering system, and a confirmation that expires, works once and is tied to the person who was asked.
- **Honest reporting.** Failed experiments are published, including that their custom server was no more accurate than a generic one, and known weaknesses are listed openly.
- **Engineering discipline.** There are dedicated test folders for the MCP server and the assistant, changes went through pull requests (proposed changes that are then merged), and the latest automated build and test run on the fixes passed.

## Red flags
- **Medium:** The chat assistant was never run with a real Claude model, only with pre-written "scripted" replies, so its behaviour with a live AI is unproven. `README.md`
- **Medium:** It is hard to tell the candidate's own skill apart from the AI's: agents wrote most of the code, and the "Why" explanations for design decisions were drafted by Claude and then approved by the candidate. `docs/owner-decisions.md`, `README.md`
- **Medium:** The ordering system does not check who owns an order, so a user with valid ordering access could cancel someone else's. This comes from the original Microsoft sample; the candidate found and disclosed it but did not fix it. `docs/adr/0007-custom-mcp-server.md`
- **Low:** The experiment evidence is thin (often one run), and some runs were spoiled because the AI could see the test files. The candidate says so. `docs/experiments.md`
- **Low:** All 63 commits (saved changes) in the chat assistant pull request are from a second account, `fe-korben-dallas`, which shows the name Andrei Falinski. It is probably the same person, but please confirm. Page: `pull/10/commits`
- **Low:** The step-by-step demo of order cancellation has not been run, and its screenshots are still marked "to do". `docs/demo/mcp-cancel-order.md`
- **Low:** The automatic AI review of code changes does not work. `docs/experiments.md`, `.github/workflows/claude-code-review.yml`

## Questions for the candidate
1. Walk me through what happens from the moment a user asks to cancel an order until it is cancelled. Where could it go wrong or be abused?
2. Name two or three times an AI agent proposed something wrong. How did you notice, and what did you change?
3. Your own test showed the custom MCP server was no more accurate than a generic database one. When would you still build a custom one?
4. The assistant has not run with a real model. What do you expect to break first, and how would you test it?
5. Which parts did you write or debug by hand, and whose is the `fe-korben-dallas` account?

*What to listen for:* specific examples and trade-offs in their own words, not general statements.

## Scores
- **Fit for the role: 8.** The project is squarely about MCP and agentic AI, with the main gap being no proven run of the assistant with a live model.
- **Code quality: 7.** The structure, tests and the confirmation code I saw look careful, but I saw only a small part of the code and ran none of it.
- **Security: 7.** Security was clearly designed in and limits are disclosed, but the order-ownership gap remains and the setup is meant for one developer's machine (no encrypted connection to the MCP server).
- **Evidence of own work: 5.** There are recorded decisions where they overruled the agents, but that record is the project's own account, and I saw no human review comments on the two recent pull requests I opened.

## Verdict
**Yes, invite them to an interview. Fit score: 8 out of 10.**

For a role about MCP and agentic AI, this is strong and relevant evidence that they can direct AI agents to deliver a working design with safety controls. It is **not** evidence that they can write this code unaided. If the job needs strong hands-on programming, have an engineer add a live coding or code-reading exercise.

One thing to know: the project's notes say the candidate asked AI "reviewers", including one playing a recruiter, to critique it and then made fixes. That is reasonable preparation, but it means the presentation has been polished for readers like you, so weigh the interview more than the documents.

## Confidence
**Medium.**

**What I read** (mostly through a web tool that returns condensed summaries, not the full text):
- Repository front page and `README.md` (on the default `ai-workflow` branch; the `main` branch shows the original Microsoft README)
- `docs/experiments.md`, `docs/owner-decisions.md`, `docs/adr/0007-custom-mcp-server.md`, `docs/demo/mcp-cancel-order.md`
- `src/eShop.Mcp/README.md`, `Program.cs`, `Tools/CancelOrderTool.cs` (summary), `Tools/CancelConfirmation.cs` (code shown), `Ordering/OrderingApiClient.cs` (key lines)
- `src/eShop.Assistant/Program.cs`, `.mcp.json`, `eShop.Web.slnf`, `.github/workflows/pr-validation.yml`
- Folder listings for the MCP server, assistant, pipeline, tests and workflows
- Pull request list, pull requests #10 and #11, the commits of #10, the first page of automated runs, and both GitHub profiles

**What I could not check:**
- I ran nothing. The test counts the candidate reports (for example 506 of 506) are their claim.
- The branch commit history and the MCP folder history did not load (GitHub refused with "too many requests").
- I did not read the assistant's safety-rule or approval code, the pipeline code or the test contents.
- I could not confirm who the second account belongs to, or the candidate's work history.

`````
