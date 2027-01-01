# Step 32. Mutation testing and replay timing (M)

Status: todo. Branch: `stage-2c/32-mutation-testing`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E27](decisions.md#e27).

- **Agent:** orchestrator (the Stryker runs, after asking the developer for a free machine), `test-writer`
- **Depends on:** 31
- **Goal:** the tests of the redesign are strong, and replay is still fast enough.

## What we do

1. Skill `mutation-testing` on `Budget.Domain`, `Budget.Application`, `Accounts.Application`, `Shared.Kernel` and the two Infrastructure projects that changed. Survivors in the state builder, the conversions, the rates of a limit, credits and the write path get a test or a reason.
2. `ReplaySpeedTests` with accounts, three currencies and a limited bucket in several of them, at the sizes of stage 2 (about 1,800 and 6,156 entries). Compare with 70 ms for the overview and 79 ms for a command.
3. The extra reads are part of the timing: `GetAccountDirectory` on every command, and `GetKnownRatesAsync` for 24 and 120 month ends on a store with ten years of daily rates, on the overview, the plans page and a definition command.
4. Results in `docs/testing/test-audit.md`.

## Done when

- test-audit has the round with date, scores and the survivors that stay, each with its reason.
- The overview and one command are below 150 ms at 6,156 entries (warm medians); if not, the developer decides what follows before step 33.
