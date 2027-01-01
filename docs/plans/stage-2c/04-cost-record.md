# Step 4. Costs recorded by the hook, not by the step (M)

Status: done. Branch: `stage-2c/04-cost-record`. Plan: [stage 2c](../stage-2c-plan.md).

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

## Decided during the step

- **Prices:** read on 1 Jan 2027 from `https://platform.claude.com/docs/en/about-claude/pricing`, in USD per million tokens: list prices at standard speed.
- **Cost per turn:** each turn is priced with its own model, because Haiku 5.5 costs more for a prompt over 100,000 tokens.
- **Unknown:** a turn with tokens makes the cost of its agent and of the session "unknown" when its model has no price, when its speed is not "standard", or when it wrote to the cache and the transcript does not say for how long. A turn without tokens (`<synthetic>`) needs no price.
- **A session's step:** its line gains `branch`, the branch other than `main` with the most turns of the main session, from the transcript's `gitBranch`. All of the session's cost goes to that step.
- **Older lines** without a branch or a cost, and lines whose cost is "unknown", are measured again from the transcript for `--stage`, if it is still there. The log is not rewritten. The table says how many sessions could not be placed.
- **The stage table:** per step a total row and a row per kind of agent. The shares are shares of the cost, like the measured 46, 29 and 25 %.
- **Removed:** `--branch` and `--markdown` of `token-usage.mjs`; only the token block used them.
- **Details, settled after the implementation:**
  - A turn with tokens and no `speed` field counts as "unknown" too. A detached checkout (`HEAD`) is no step's branch, like `main`.
  - A branch of the stage without a step number gets a row after the numbered steps.
  - An unknown cost makes the step's total, that kind of agent's row and the stage's total "unknown"; the other rows keep their numbers.
  - Sessions that could not be placed are counted over the whole log, because their stage is not known.
  - A line that is measured again takes the whole transcript as it is now.
- **Never logged:** `--stage` also counts the stage's sessions that have a transcript but no log line (found in review).
- **Earlier steps:** their costs are saved in `results.md` now, because Claude Code deletes old transcripts.

## Result

- **Built:** every session's log line holds its cost, per agent and in total, and the branch it worked on. `token-usage.mjs --stage <phase>` prints one table for a stage. `step-context.mjs` gives the previous step's merge note only, so a step spends nothing on measuring tokens.
- **A real session** (headless, one turn on Haiku 5.5) was logged by the hook on branch `stage-2c/04-cost-record`: 2 input, 28,327 cache write, 0 cache read and 4 output tokens, cost 0.0056676 USD.
- **`--stage 2c`** prints its table: step 1 cost 4.98 USD, step 2 7.46, step 3 6.72. `--stage 2`, from step 17 on: 292.95 USD, of it cache writes 46 %, reads 29 %, output 25 %, the shares that the plan states. Both are saved in `results.md`.
- **Found in review:** APPROVE with two MINOR findings, both fixed, then APPROVE with none.
  - `docs/CONVENTIONS.md` still described the token block.
  - A session that was never logged was missing from the stage table without a word. The table now counts such sessions. One of step 2 is among them; why it has no line was not looked into, and it may still be open.
  - Also fixed: the price check compared only the sum of a model's prices; it now compares each one.
- **Verified:** `verify.ps1` passed: 689 of 689 hook checks (650 before the step), hygiene clean, guidance 0 findings. The reviewer compared the prices with the public list. Before the two fixes, four cost rules were broken one at a time in a copy outside the repository, and the self-test caught each.
- **Not verified:** the builds and the .NET tests did not run locally, because no code differs from `main`; CI runs them. No end-to-end run, for the same reason. The cost of a long session with subagents, logged by the hook when it ends: the first one is the session of this step.
- *Merged as PR #158 (`2e93571`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
