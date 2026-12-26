---
name: token-usage
description: Measure how many Claude Code tokens a FinTrack plan step cost (orchestrator and each subagent) and record it in results.md, to see whether a change to the guidance or the workflow helped. A plan step's cost is recorded by run-plan-step at the start of the next step; use this for a session outside a plan step, or to check one again.
disable-model-invocation: true
argument-hint: "[step branch or session id prefix]"
---

# Measure a step's token usage

Every session is measured when it ends: the `SessionEnd` hook (`.claude/hooks/session-usage.mjs`, registered in `.claude/settings.json`) appends one JSON line per session to `.claude/metrics/sessions.jsonl` (ignored by git). Lines hold counts only. A session that was resumed has one line per end; the last line of a session is the whole of it.

**Plan steps are recorded automatically**: `run-plan-step` (phase 0) gets the block from `scripts/dev/step-context.mjs`, which runs the `--branch` command below, and commits it on the next step's branch. How the step went (agents, verdicts, failed checks) is in `node scripts/dev/workflow-report.mjs <branch>`. Run this skill by hand for anything else, such as a session that was not a plan step, or to check a step again.

1. Print the blocks:
   - For a step: `node .claude/skills/token-usage/scripts/token-usage.mjs --branch <step branch>`. It takes the sessions that have ended (those in the log) and name the branch, skips those that only mention it (it lists them), and prints a ready block for each.
   - For one session: `node .claude/skills/token-usage/scripts/token-usage.mjs --session <id prefix> --markdown`. Find the ID with `--list [--grep <text>]` (newest first, with how often the text is named).
   - Without `--markdown`, `--session` prints the full table (first context, cache writes, times); add `--sources` to see which tool results filled the orchestrator's context.
2. Add the block to [results.md](results.md) under "Later steps", in the format of the blocks there: fill in the step and its kind (Web or back end, size), shorten the agent names, merge a step's two sessions (handover) into one block, and write one line on what changed or what was learned. Compare only with steps of similar kind.
3. The edit goes into the next step's branch (or its own `docs:` change), never straight to `main`.

Run every command from the repository root: the script finds the transcripts from the current folder.
