# Step 32c. End-to-end suite: the phase 2 scenario (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/32c-e2e-scenario`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C29](decisions.md#c29). Rows and figures: [scenario.md](scenario.md).
- **Goal:** rows 1 to 21 of scenario.md, its three closing rows (Overview, Journal, Accounts tab) and its offline check run through the UI without a person.
- **What we do:**
  - **One explicit test, `Phase2Scenario`.** Every row builds on the ones before, so the rows are named steps of one test, in order, on one database of their own. A failure names the row and the value; later rows are not run.
  - **All actions go through the UI.** The Api is not used to enter data. Figures are read as text with Playwright's waiting assertions (no fixed sleeps); white space, no-break spaces included, is collapsed before comparing.
  - **Dates:** `ScenarioMonths` gives M, M-1 and M-2 from one "today" in `Europe/Warsaw`, taken at the start. A run that crosses midnight fails with that reason, not with a wrong figure.
  - **Figures:** the numbers in scenario.md are written as literals, never computed by the app's code. Only converted figures depend on rates; with 32b's stub they are:
    - row 12, converted: 16 300,00 (M-2, at 4.0000), 15 200,00 (M-1, at 4.2000), 15 650,50 (M, at 4.1000) PLN;
    - after row 21, the Overview's converted total: 16 650,50 PLN (14 580,00 + 505,00 EUR at 4.1000).
    - On the first days of a month before its first business day, M's rate is still M-1's. The test takes that rate from `Rates.RateOn` for `Rates.Today` (class `SuiteRates`); a fast test covers such a day.
  - **Row 11, CSV:** download the file and compare its cells with the row's figures (separator `;`, UTF-8 with a BOM). That Excel opens it as columns stays a manual check (step 33).
  - **Row 15:** names, amounts, shares and their sum, and that `Unallocated` is shown. Whether the colours look the same on every chart stays a manual check.
  - **Offline** (scenario.md, item 3), as a last part of the same test: stop the Api, delete the stored rate sets of M-1's end from the suite's own database, start the Api with an unreachable rate address, and check the gap, its reason and the figures that stay.
  - **Page helpers** (`BucketsPage`, `EntryForm`, `ReconcilePage`, ...): small classes that find elements by role, label and visible text, as a person does. No CSS class of MudBlazor where a role or label exists.
    - An element that cannot be found that way is probably an accessibility gap. Report it: `frontend-implementer` adds the label in this step, and no test ID is added while a label would do.
- **A row that fails because the app is wrong is a finding,** not a reason to change the row. It is fixed with the skill `fix-bug`, by the area's agent, on its own `fix/` branch, and this step waits for it. A row whose text in scenario.md is out of date is corrected there, with the reason in the Result note.
- **Prove that the test can fail:** three hand mutations in `src/`, each caught at the expected row (made by hand and restored: `scripts/dev/mutate.mjs` neither publishes nor runs explicit tests): an income figure that counts opening balances (row 4), a repayment split that ignores proportions (row 7), an `unbudgeted` that counts as a difference (row 19).
- **Done when:** three local runs in a row and one `workflow_dispatch` run in CI are green; the Result note lists each row with "suite" or "by hand, step 33"; the run time is recorded.
- **Depends on:** 32b. **Agent:** `test-writer`, in two calls: rows 1 to 11, then rows 12 to 21, the closing rows and offline.
