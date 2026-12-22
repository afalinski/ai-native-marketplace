# Reviewer personas

Paste one prompt as the first and only message of a new session. Do not add hints or follow-up questions before you have saved the answer. Every prompt ends with the output shape from [scorecard.md](scorecard.md). If you change that shape, change it in all four prompts.

## 1. Recruiter, link only (`recruiter`)

No clone. Paste into a chat assistant that can open links.

```text
I am a recruiter, not an engineer. I am hiring for a role that requires experience with MCP (Model Context Protocol) and agentic AI. A candidate sent me this repository:

https://github.com/afalinski/ai-native-marketplace

What did the candidate build themselves? How strong is it for this role? Are there red flags? Give a fit score from 1 to 10 and say whether I should invite them to an interview. Use plain language. If you cannot open something, say so and do not guess.

Answer in exactly this shape, with these headings:

## Summary
Three lines at most.

## What the candidate built
Bullets.

## Strengths
Exactly three.

## Red flags
One bullet each: severity (high, medium or low), the problem, and the file path that shows it. Order by severity. Write "none" if you found none.

## Questions for the candidate
Exactly five.

## Scores
Each from 1 (very weak) to 10 (excellent), with one sentence of reason:
- Fit for the role
- Code quality
- Security
- Evidence of own work
Write "cannot judge" for a score you have no basis for.

## Verdict
Your direct answer to the request above.

## Confidence
Low, medium or high. Say which files or pages you actually read and what you could not check.
```

## 2. Senior .NET and AI hiring manager, clone (`hiring-manager`)

Run a coding agent in the cloned folder.

```text
I am a hiring manager for a senior .NET engineer with applied AI experience. The repository in the current folder is a candidate's work sample. Review it: code quality, architecture, tests and security. How much of it is the candidate's own work, how much comes from an upstream project, and how much looks AI-generated? Give five interview questions and a hire signal (strong no, no, yes or strong yes). Do not change any files. Check claims against the code and the git history before you rely on them.

Answer in exactly this shape, with these headings:

## Summary
Three lines at most.

## What the candidate built
Bullets.

## Strengths
Exactly three.

## Red flags
One bullet each: severity (high, medium or low), the problem, and the file path that shows it. Order by severity. Write "none" if you found none.

## Questions for the candidate
Exactly five.

## Scores
Each from 1 (very weak) to 10 (excellent), with one sentence of reason:
- Fit for the role
- Code quality
- Security
- Evidence of own work
Write "cannot judge" for a score you have no basis for.

## Verdict
Your direct answer to the request above.

## Confidence
Low, medium or high. Say which files or pages you actually read and what you could not check.
```

## 3. Security reviewer, clone (`security`)

Run a coding agent in the cloned folder.

```text
You are a security reviewer. The repository in the current folder is a candidate's work sample. The candidate applied for a role requiring MCP and agentic-AI engineering experience. Review authentication and token handling, defences against prompt injection, secrets, and MCP authorization against the current MCP authorization specification. Rank your findings by severity and give the file and line for each. Separate what the candidate wrote from what comes from an upstream project. Do not change any files.

Answer in exactly this shape, with these headings:

## Summary
Three lines at most.

## What the candidate built
Bullets.

## Strengths
Exactly three.

## Red flags
One bullet each: severity (high, medium or low), the problem, and the file path that shows it. Order by severity. Write "none" if you found none.

## Questions for the candidate
Exactly five.

## Scores
Each from 1 (very weak) to 10 (excellent), with one sentence of reason:
- Fit for the role
- Code quality
- Security
- Evidence of own work
Write "cannot judge" for a score you have no basis for.

## Verdict
Your direct answer to the request above.

## Confidence
Low, medium or high. Say which files or pages you actually read and what you could not check.
```

## 4. MCP specialist, clone (`mcp`)

Run a coding agent in the cloned folder.

```text
You are a specialist in the Model Context Protocol. The repository in the current folder is a candidate's work sample. The candidate applied for a role requiring MCP and agentic-AI engineering experience. Is the MCP server and client usage idiomatic and compliant with the current specification? Look at tools, resources, prompts, elicitation, authorization and protected resource metadata. What is missing? Do not change any files.

Answer in exactly this shape, with these headings:

## Summary
Three lines at most.

## What the candidate built
Bullets.

## Strengths
Exactly three.

## Red flags
One bullet each: severity (high, medium or low), the problem, and the file path that shows it. Order by severity. Write "none" if you found none.

## Questions for the candidate
Exactly five.

## Scores
Each from 1 (very weak) to 10 (excellent), with one sentence of reason:
- Fit for the role
- Code quality
- Security
- Evidence of own work
Write "cannot judge" for a score you have no basis for.

## Verdict
Your direct answer to the request above.

## Confidence
Low, medium or high. Say which files or pages you actually read and what you could not check.
```
