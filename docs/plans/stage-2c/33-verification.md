# Step 33. Verification and docs sync (M)

Status: todo. Branch: `stage-2c/33-verification`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E2](decisions.md#e2) (its end), [E25](decisions.md#e25), [E26](decisions.md#e26); the check is [scenario.md](scenario.md).

- **Agent:** orchestrator; `tester` (exploratory session); `frontend-implementer` and `ledger` for findings
- **Depends on:** all
- **Goal:** the stage does what the plan says, the documents describe it, and phase 3 can be planned.

## What we do

1. Clean clone, build, tests, the suite, the weekly jobs by hand.
2. An exploratory session of `tester` on a throwaway database, with the parts that the scenario does not cover.
3. `docs/GETTING-STARTED.md` rewritten for the new model: setup, places, exchanges, why a plan can ask again when a rate falls and how a month is closed (E11), payments in another currency, reconciling an account, investment buckets until phase 3, fixing mistakes.
4. ARCHITECTURE: no "planned in plan 2c" is left; the exception of E2 is closed. DESIGN, README, CONVENTIONS, `.claude/rules/` and **the agents** (what the redesign renamed). The list in `entry-types.md` fits the code.
5. `CLAUDE.md`: "Current phase" says that stage 2c is complete and phase 3 is planned next.
6. The stage's cost (`token-usage.mjs --stage 2c`; the table replaces the one that step 20 wrote, unless the local log no longer holds the steps before it), whether the reviews of C steps before code found anything, and whether *End-to-end tests* had false alarms. The developer decides whether it becomes required.
7. The run of "Tests on the newest MongoDB", if step 6 could not see it.

## Done when

- Every box in the index, "Stage 2c is complete when", has its evidence.
- `git grep -n "planned in plan 2c"` finds nothing.
- The developer has read GETTING-STARTED once along the running app. Their own checks (phone, screen reader, Excel, scheduled backup) are listed as open and hold up nothing.
