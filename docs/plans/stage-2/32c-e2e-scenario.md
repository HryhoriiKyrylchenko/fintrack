# Step 32c. End-to-end suite: the phase 2 scenario (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/32c-e2e-scenario`.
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

## Decided during the step

1. **The journal is read from the Api in rows 6, 17, 18 and 19:** no page shows which entries are one group, and "nothing was written" is exact that way. Nothing is entered through the Api.
2. **Accessibility gaps fixed in the app** (`frontend-implementer`, markup only): the `main` landmark; a named group for each bucket card and the total card on the Overview, each currency card of the monthly report and of Reconcile, and each home-account part of Reconcile; list roles for the Overview's "By currency" and the balance history. DESIGN 10 has the rule. The points of a line chart have no name of their own: the table is their equivalent.
3. **The 15 s time-out of Playwright's assertions is set in `E2ETest`,** the same for every test, because Playwright keeps it for the whole process.
4. **Offline deletes the rate sets of M-1's end and of the seven days before it,** the most that an earlier rate may bridge (`FxRateCoverage`), and no recorded range. `AppFixture.RestartApiWithoutStoredRatesAsync` does it on the suite's own database, with the Api stopped.
5. **Before M's first business day the offline part fails with that reason** (the newest rate is one of those it must delete), after all rows have passed. The weekly run is on a Monday, so only a manual run can meet it.
6. **Corrected in scenario.md, because the app is right:** Cash has two observations, as rows 8 and 19 both record it; row 20's "unbudgeted 0,00" and the closing Overview's "due 0,00" are shown by leaving the line out; the net contributed is on the bucket history, not on the Overview; item 3 is not possible before M's first business day.

## Result (28 Dec 2026)

- **Built:**
  - `Phase2Scenario` in `tests/FinTrack.E2E.Tests/Scenario`: one explicit test with the first run, rows 1 to 21, the closing rows and offline; `ScenarioMonths` and `ScenarioRates` (the dates, and the converted figures as literals); the page helpers in `Pages/`, which `StartTests` uses too; fast tests in the `HarnessTests` files.
  - `SuiteDatabase.DeleteStoredRatesAsync` and `AppFixture.RestartApiWithoutStoredRatesAsync` for the offline part.
  - In the app, markup only: roles and names (decision 2).
  - Docs: CONVENTIONS, DESIGN 10, `.claude/rules/tests.md`, scenario.md, step 33.
- **Who checks what:**

| Row | Checked by |
|---|---|
| 1 to 10, 12 to 14, 16 to 21 | suite |
| 11 | suite (separator, BOM, figures); that Excel opens the file as columns: by hand, step 33 |
| 15 | suite (names, amounts, shares, their sum, Unallocated); the colours: by hand, step 33 |
| Overview, Journal, Accounts tab | suite |
| Offline (item 3) | suite |

- **No fault in the app's figures or behaviour was found.** One older layout fault is open: at 360 px the chip "Recorded with other accounts" in the balance history dialog runs over its outline.
- **Found in review:** the first round had 2 MAJOR findings, both fixed: row 21's check of M-1's last day had no figure of that day and could not fail; the handover note claimed three runs for the final code that came before the last fixes. 4 MINOR findings were fixed as well (the chart's gap offline, and three texts).
- **Verified:**
  - Three local runs of the whole suite in a row on the final code, with Edge: total 2, failed 0 each; 4 min 01 s, 3 min 57 s and 4 min 03 s, the scenario 3 min 18 s to 3 min 21 s. Three runs earlier the same evening took about 3 min 10 s, the scenario about 2 min 45 s; from the run at 23:13 on, before the review fixes, it was the longer time. The cause was not looked into.
  - CI, `workflow_dispatch` run 52403597819 of the branch, with Chrome on Linux: green in the second attempt, total 2, failed 0; the scenario 2 min 22 s, the job 5 min 25 s. The first attempt crossed midnight in Warsaw and was refused with exactly that reason, so the guard is proven in a real run. The second ran just after midnight in Warsaw, while UTC was still on the day before.
  - Of that run's other jobs, four were green, six were cancelled as not needed, and "Tests on the newest MongoDB" had failed before that: the container of `mongo:latest` was not running after its start, before any build. The cause was not looked into; the scheduled run on `main` the same day was green.
  - All of these runs used MudBlazor 9.16.0. With 9.17.0 (#146, merged into this branch afterwards) the whole suite passed once locally, on the same content: total 2, failed 0, 4 min 05 s.
  - Hand mutations: 3 of 3 caught at the expected row, each in a published app: income that counts opening balances (row 4: 15 500,00 instead of 3 500,00), a repayment split in equal parts (row 7: 500,00 instead of 750,00), unbudgeted money counted in the difference (row 19: 0,00 instead of -1 000,00). `src/` was restored and compared by hash.
  - Reconcile, the Overview and the balance history dialog at 1280 px light and 360 px dark, on screenshots.
- **Not verified:** a run on the days before a month's first business day (fast tests of the figures only); the added roles and names with a screen reader (step 33).
- *Merged as PR #147 (`73ef04a`); CI green on the pull request and on `main` (5376 tests, 5 explicit skipped). The open layout fault, the chip in the balance history dialog, was fixed afterwards in PR #148.*
