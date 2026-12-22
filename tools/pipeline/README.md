# Agent pipeline (issue to PR)

Two commands, one per human gate. Design: `docs/superpowers/specs/2026-11-16-agent-pipeline-design.md`.

```bash
node tools/pipeline/pipeline.mjs spec  <issue>
node tools/pipeline/pipeline.mjs build <issue> [--pr] [--fresh]
```

## Gates

1. `spec <n>` reads the issue (`gh issue view`), runs the analyst and stops at `.work/<n>/spec.md`. Read and edit it. Running `build` counts as approval; an edited spec is logged as a `spec-edited` intervention. A second `spec` keeps the old file as `spec.prev.md` (`spec-rerun`).
2. `build <n>` plans, runs up to 3 implement/test/review rounds, runs docs, and commits on branch `agent/<n>` in the worktree `.work/<n>/wt`. Without `--pr` it stops there. Merging the PR (or branch) is the second gate.
   - `--pr`: `git push -u origin agent/<n>`, then `gh pr create` with `report.md` as the body. Outward action, never the default.
   - `--fresh`: remove an existing worktree/branch and rerun (`build-rerun`). Without it, an existing `agent/<n>` aborts the run.

## What makes a round green

- `dotnet build eShop.Web.slnf` passes, and the tests of every mapped project pass. A changed file under `src/<P>/` maps to `tests/<P>.UnitTests` and `tests/<P>.FunctionalTests` (a trailing `.API` is dropped); a changed test project is run as well.
- At least one test was executed. No mapped project, or only skipped tests, is a failed round: `tests.txt` says `NO TESTS RAN` and asks the implementer for a test. If only `docs/`, `tools/` and root `.md` files changed, nothing is .NET-testable: the build escalates right after that round, without a review; make such a change by hand.

## After the last round

Only notes may change after the tests: `CLAUDE.md` and `docs/`, the same paths that the docs-writer's hook allows. The orchestrator compares file contents before and after the docs-writer. Any other change escalates and nothing is committed. If notes changed, it builds once more before the commit, and a failed build escalates too.

## Artifacts (`.work/<n>/`, gitignored)

`issue.md`, `spec.md`, `spec.sha256`, `plan.md`, `round-<k>/{diff.patch,tests.txt,review.json,review.md}`, `runs/<role>-<k>.json` (raw `claude -p` output), `diff.patch` (final), `escalation.md` (on escalation), `report.md`, `metrics.json`, `interventions.json`, `wt/`.

Costs are `total_cost_usd` from the client, a client-side estimate, not a bill.

## Exit codes

- `0` success
- `1` error: bad input, `spec.md` not found, existing branch without `--fresh`, Docker down while functional tests are needed, analyst or planner failure
- `2` escalation: nothing .NET-testable in the change, 3 rounds without green tests and zero blocking findings, the reviewer gave no verdict, the docs-writer changed a file outside the notes, or the build after it failed. No commit, no PR.
- `escalation.md` lists the open blocking findings, the implementer's last message (from `runs/implementer-<k>.json`) and the last test run.

## Paths the pipeline cannot change

`lib/protected.mjs` (`PROTECTED_PATHS`, now `.claude/**`). Claude Code denies edits there even under `acceptEdits`. The analyst and planner are told to keep these paths out of scope and to list such changes under `## Human after merge`; the reviewer is told that those items are never blocking. `spec` prints a warning when the spec asks for a protected change outside "Out of scope" and "Human after merge".

## Requirements

- Node 23, git, `claude` on PATH (or `PIPELINE_CLAUDE_BIN`), `gh` logged in.
- Docker running when the change maps to a `tests/*.FunctionalTests` project.
- `.claude/` (agents, hooks) committed before a run: the worktree is created from `HEAD`.
- Tests only: `PIPELINE_CLAUDE_BIN=<node> PIPELINE_CLAUDE_PREFIX_ARGS='["fake.mjs"]'` runs a fake claude script.

Run the tests: `node --test "tools/pipeline/lib/*.test.mjs" "tools/pipeline/*.test.mjs" .claude/hooks/hooks.test.mjs`
