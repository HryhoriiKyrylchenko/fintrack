# Step 31. End-to-end suite: the new scenario, and tests that can fail (C)

Status: todo. Branch: `stage-2c/31-e2e-scenario`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E27](decisions.md#e27); the rows are in [scenario.md](scenario.md).

- **Agent:** `test-writer`
- **Depends on:** 30
- **Goal:** the suite tells the story of the new model from an empty database, and each test is known to be able to fail.

## What we do

1. `Phase2Scenario` becomes the scenario of [scenario.md](scenario.md); page objects are reused. Rows that earlier steps already automated are merged, not kept twice.
2. **Tests that were only read:** of step 32d of stage 2, tests 4 to 6, 8 to 11 and parts of 7, those that still exist. Break the app once for each (a mutation in the copy that `mutate.mjs` makes, or an intercepted answer) and see it fail. A test that cannot fail is repaired or removed.
3. **Midnight:** a run that crosses midnight in the owner's time zone. Fix the scenario's day at the start and derive every date from it; where the app itself uses the clock, wait past midnight or start with a day's distance. Show it with a run whose time zone puts midnight inside the run.
4. The time of the suite: at most 8 minutes in CI.

## Done when

- `pwsh scripts/run-e2e.ps1` is green three times in a row, and once across midnight.
- The Result note has a table: each behaviour test, how it was broken, and that it failed.
- The suite's CI job is green on the pull request.
