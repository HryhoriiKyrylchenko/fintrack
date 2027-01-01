# Step 4. Costs recorded by the hook, not by the step (M)

Status: todo. Branch: `stage-2c/04-cost-record`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E22](decisions.md#e22), [E24](decisions.md#e24).

- **Agent:** `backend-implementer`
- **Depends on:** 2
- **Goal:** a plan step spends no tokens on measuring tokens.

## What we do (tests first)

1. `token-usage.mjs`: a dated price table per model for input, cache write (both lifetimes, if the transcript tells them apart), cache read and output. `--json` gains the cost per agent and in total. An unknown model gives "unknown", never zero. Check the prices against the public price list on the day and write its address and date into the table.
2. `session-usage.mjs`: the line in `sessions.jsonl` holds the cost. A failure stays silent for Claude Code, as today.
3. `token-usage.mjs --stage <phase>`: one table for a stage from `sessions.jsonl`: per step the cost, the turns and the share of each kind of token; both names of the tester as one.
4. `step-context.mjs`: the previous step gives its merge note only. The token block and the look into `results.md` go.
5. The skills `token-usage` (read once per stage) and `run-plan-step` (phase 0), and in `results.md` the statement that cache reads dominate: cache writes are the largest part (46 %, reads 29 %, output 25 %, measured 20 to 31 Dec 2026).

## The self-test covers

- A transcript with a known model: the cost to the cent. With an unknown one: "unknown" and the tokens still counted.
- A resumed session with several lines counts once.
- `step-context.mjs` prints the merge note and no token block.

## Done when

- The self-test passes.
- After one real session, `sessions.jsonl` has a line with a cost (quoted in the Result note, counts only).
- `node .claude/skills/token-usage/scripts/token-usage.mjs --stage 2c` prints a table.
