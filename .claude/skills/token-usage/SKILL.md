---
name: token-usage
description: Measure how many Claude Code tokens a FinTrack plan step cost (orchestrator and each subagent) and record it in results.md, to see whether a change to the guidance or the workflow helped. Run after a step is merged.
disable-model-invocation: true
argument-hint: "[step number or session id prefix]"
---

# Measure a step's token usage

Every session is measured when it ends: the `SessionEnd` hook (`.claude/hooks/session-usage.mjs`, registered in `.claude/settings.local.json`) appends one JSON line per session to `.claude/metrics/sessions.jsonl` (ignored by git). Lines hold counts only. A session that was resumed has one line per end; the last line of a session is the whole of it.

1. Find the step's sessions. Usually one; two when the step was handed over to a fresh session after the implementation.
   - From the log: the lines whose `from`/`to` fall in the step's days.
   - Or: `node .claude/skills/token-usage/scripts/token-usage.mjs --list --grep <step branch>` (newest first, with how often the branch is named).
2. Print the table for each session: `node .claude/skills/token-usage/scripts/token-usage.mjs --session <id prefix>`. Add `--sources` to see which tool results filled the orchestrator's context.
3. Add a block to [results.md](results.md) under "Later steps", in the format of the blocks there: step, kind (Web or back end, size), session's first 8 characters, one row per agent, the total, and one line on what changed or what was learned. Compare only with steps of similar kind.
4. The edit goes into the next step's branch (or its own `docs:` change), never straight to `main`.

Run every command from the repository root: the script finds the transcripts from the current folder.
