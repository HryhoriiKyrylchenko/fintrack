---
name: token-usage
description: Show what the plan steps of a FinTrack stage cost in Claude Code tokens and dollars (orchestrator and each kind of agent), and record the stage's table in results.md, to see whether a change to the guidance or the workflow helped. Read once per stage; a step spends nothing on it. Also measures a single session.
disable-model-invocation: true
argument-hint: "[stage phase or session id prefix]"
---

# What a stage cost

Every session is measured when it ends: the `SessionEnd` hook (`.claude/hooks/session-usage.mjs`, registered in `.claude/settings.json`) appends one JSON line to `.claude/metrics/sessions.jsonl` (ignored by git), with the tokens, the cost and the branch the session worked on. Lines hold counts and names only. A session that was resumed has one line per end; the last one is the whole of it.

**No step records its own cost.** Read the log once, at the end of a stage:

1. `node .claude/skills/token-usage/scripts/token-usage.mjs --stage <phase>`, such as `2c`: per step the cost, the turns and the share of each kind of token in the cost, with a row per kind of agent. Two lines below it count the sessions that it lacks: those without a branch or transcript, and those of the stage that were never logged.
2. Add the table to [results.md](results.md) under a heading for the stage, with a few lines on what was learned. Compare only steps of a similar kind (Web or back end, size).
3. The edit goes into the stage's last step, or its own `docs:` change, never straight to `main`.

For one session: `--session <id prefix>` prints its table. Find the ID with `--list [--grep <text>]` (newest first, with how often the text is named); add `--sources` to see which tool results filled the orchestrator's context. How a step went (agents, verdicts, failed checks) is in `node scripts/dev/workflow-report.mjs <branch>`.

**How the cost is worked out:** list prices from the table in the script, which names its source and date, for every turn with its own model. It is a measure for comparing steps, not a bill. "unknown" means that a turn could not be priced, such as on a model that the table lacks: add the price from the source, with the new date. The cost that a line already holds stays as it was logged.

Run every command from the repository root: the script finds the transcripts from the current folder.
