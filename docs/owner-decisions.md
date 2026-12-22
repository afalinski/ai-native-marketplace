# Decisions I made against or beyond the agents' proposals

Most of the code in this repository was written by AI agents (Claude Code). This page lists the points where I changed the direction: where I rejected an agent's proposal, set a constraint the agents had to follow, or judged a result as not good enough. Each line points to where the outcome is visible.

## Stage 3: the agent pipeline

- **No API credits on top of the subscription.** The agent switched the CI review to a paid Console API key. I reverted it and kept the subscription token, accepting that the CI review then failed on an upstream bug. The PR with the switch was closed, and the review now runs locally. See [ADR-008](adr/0008-agent-pipeline.md), amendments, and [E14](experiments.md#e14-ai-review-in-ci-with-a-pro-subscription-token-2026-11-17).
- **Do not tune the rounds during the live run.** In E13 I told the agent not to raise the round limit when the run started to fail. The run escalated after 3 rounds, which is the result I wanted to see. See [E13](experiments.md#e13-agent-pipeline-on-a-medium-task-issue-4--arch-06-2026-11-16).
- **Lint rules are not switched off.** When markdownlint reported 513 errors, the rule was to fix the documents, not to disable rules. Any rule an agent wanted to turn off needed my approval with an argument. None was turned off. See [.markdownlint.json](../.markdownlint.json).

## Stage 3b: the chat assistant

- **The design choices D1 to D7** in [ADR-009](adr/0009-eshop-assistant.md) were mine. The agent laid out the options, and I picked:
  - two users, one with the `support` role and one customer;
  - token exchange on both hops instead of passing the user's token along;
  - `IChatClient` with function invocation instead of a hand-written loop;
  - a host-side card plus a bound answer to the server's confirmation;
  - Sonnet as the model;
  - a separate React SPA.
- **The system prompt lives in a file (D7).** This was not in the agent's first design. I added it so the prompt can be read and changed without touching code.
- **Tests never need the API key.** The model sits behind an interface, and every test uses a fake or a scripted client. This was a constraint from the start, not a later fix.
- **The first UI was not good enough.** The agent's UI worked, but it looked like a mock-up. I asked for a proper product design, renamed it to the project's name, and asked what the Activity panel is for. It is now closed by default. See [src/eShop.Assistant.UI](../src/eShop.Assistant.UI/).
- **MCP access follows the spec.** After the MCP server started to require tokens, the agent offered three paths: spec OAuth, a development token script, or only updating the docs. I chose spec OAuth with a pre-registered client. See [src/eShop.Mcp/README.md](../src/eShop.Mcp/README.md).
- **No live run with a real model.** The agents planned a paid live check. I decided that the review of this work does not need it. It is stated as a limit instead of being implied. See the README "Known limits".

## Presenting the work

- **An honest authorship line.** The agent's first README sentence understated how much code AI wrote. I chose the wording in the README's opening paragraph.
- **The cold review before calling it done.** I asked for independent AI reviewers with the personas of a recruiter, a hiring manager, a security reviewer and an MCP specialist. Their findings were then fixed or written down as known limits. The kit is in `eval/repo-review/`.
- **The "Why" sections of ADR-007, ADR-008 and ADR-009** were drafted by Claude from the reasons I gave during the work, and I approved them.
