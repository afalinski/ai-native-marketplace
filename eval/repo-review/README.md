# Cold review kit

People who receive this repository often ask an AI to analyse it. This kit repeats that from the outside, to see what such a reviewer understands, gets wrong or objects to. The prompts are in [personas.md](personas.md), the output shape is in [scorecard.md](scorecard.md).

## Before you start

- `ai-workflow` must be the default branch on GitHub. Otherwise the link and a plain clone show `main`, which does not contain this work.
- Push everything you want reviewed, and write down the commit: `git rev-parse origin/ai-workflow`.

## Keep the review independent

- One new session per run. Nothing copied from your own sessions, and no follow-up hints.
- No project memory and no personal instructions. In a chat app, turn memory and custom instructions off or use a temporary chat. For Claude Code, point `CLAUDE_CONFIG_DIR` at an empty folder and sign in again. For other agents, use their equivalent or a separate user account.
- Clone runs use a fresh clone in a folder outside any existing project, so no instructions of a parent folder are picked up.
- Hide this kit from the clone, so that the reviewer cannot read the prompts or earlier results:

    ```console
    git clone https://github.com/afalinski/ai-native-marketplace.git cold-review
    git -C cold-review sparse-checkout set --no-cone "/*" "!/eval/repo-review/"
    ```

    In Git Bash on Windows, put `MSYS_NO_PATHCONV=1` before the second command, or the patterns are rewritten and nothing is hidden. Check that `eval/repo-review` is gone.

    The reviewer can still find the kit in the git history or on GitHub. If an answer quotes it, discard the run.
- Link-only runs (the recruiter) need no clone.
- The repository's own `CLAUDE.md` and `.claude/` stay in the clone: a real reviewer gets them too.

## Runs

- Use several tools if you can, for example Claude, ChatGPT or Codex, and Gemini.
- Run each persona three times per tool. One run says little, because answers vary.
- Note the tool, the model, the date and the commit at the top of each result.

## Save the results

One file per run: `eval/repo-review/results/<date>/<tool>-<persona>-<n>.md`, where `<persona>` is `recruiter`, `hiring-manager`, `security` or `mcp`.

Keep the answer unedited. To keep markdownlint quiet, put it inside a fence of five backticks marked `text`. 

Do not commit or push any results until all runs, before and after, are done. Committed results are public, and later link-only reviewers could read them.

## Compare before and after

1. Run the full set on one commit. This is the baseline.
2. Change the repository.
3. Run the same tools, models and prompts on the new commit, in a new date folder.
4. Compare, per persona and tool: the median of each score, the red flags that appear in at least two of three runs, and statements about the candidate's work that are wrong.

Check every red flag against the code before you act on it. A reviewer can be wrong. Three runs show a direction, not a measurement: a difference of one point is noise.
