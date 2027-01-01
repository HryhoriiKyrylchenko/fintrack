# Step 33. Phase 2 verification and docs sync (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/33-phase-2-verification`. (Step 25 before the 13 Dec 2026 revision.)
Revised and approved 25 Dec 2026: parts 1 to 5 below; before it, all rows were clicked by hand.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C29](decisions.md#c29).
- **Goal:** phase 2 is closed.
- **What we do:**
  1. **Regression suite.** `pwsh scripts/run-e2e.ps1` (steps 32b to 32d) in place of clicking rows 1 to 21 of scenario.md, on a clean clone, and once in CI (`workflow_dispatch`). Its report is the evidence for those rows.
     - *What the suite cannot do is done by hand* with the skill `e2e-run`, on `fintrack_e2e_2_step33`: the CSV of row 11 opened in Excel, the colours of row 15 across the charts, the layout of the changed pages at 360 and 1280 px in light and dark, and any row that 32c's Result note marks "by hand".
     - If the suite itself is broken, run the rows by hand the same way, and fix the suite on its own branch.
  2. **Exploratory session** by a subagent (`test-writer`, a fresh context), with the exploratory mode of step 32d: scripts with the Playwright library and the suite's helpers, invented data, no Playwright MCP.
     - *Box:* one agent call, at most 4 charters, and about 150,000 tokens in total (an estimate: there is no measurement yet; record the real use). It stops at the limit and says what it did not reach.
     - *Charters,* each "explore X with Y to find Z", chosen from what changed most and is tested least. Planned:
       - goals, limits and automatic allocation used together, changed in the middle and reversed;
       - reconciliation with home accounts while accounts are archived and balances reversed;
       - reports with no data, one day of data, and dates around the end of a month and a year;
       - several currencies with JPY, and rates that go away and come back.
     - *A finding* gives the steps, what was expected and why (rule or document), what happened, and a screenshot. The agent changes no production code.
     - *Triage by the orchestrator, then the developer:* wrong or lost money data, or a page that cannot be used, stops the phase until fixed; other faults are fixed now or listed as open with the developer's agreement; a wish goes to "Deliberately deferred".
     - *A bug* gets its own `fix/` branch and pull request (skill `fix-bug`, by the area's agent; `ledger` for the write path), with a regression test at the lowest level that shows it: a domain test for a calculation, `Behaviour/` only for what needs a browser.
  3. **Upgrade rehearsal, by the developer only** (instructions below). Claude never reads or writes the real data, the backup, the restored copy or the fingerprint files. The developer reports "equal", or the differing paths, which name fields and hold no amounts.
     - *Needs first* (`backend-implementer`, tested on two invented files): a switch `-IgnoreAdded` for `scripts/dev/api-fingerprint.ps1 -Compare`. It counts the properties that exist only in the second file and does not list them. Today each of them is a difference and the list ends after 20, so the fields that phase 2 adds could hide a changed figure.
  4. **Manual check by the developer, about 15 minutes,** on `fintrack_e2e_2_step33`:
     - *a real phone:* Overview, a deposit with the on-screen keyboard, a chart, the *More* sheet. The app answers only on `localhost`, so an Android phone needs a USB cable and port forwarding of 5180 and 7071 in Chrome's `chrome://inspect`. Do not open the Api to the network for this: it has no login before phase 6. With an iPhone this part waits for phase 6;
     - *keyboard only:* a deposit and an allocation from start to end, with the focus always visible;
     - *a screen reader* (Narrator or NVDA): the Overview, one form with an error, one chart's table. Step 32c added the `main` landmark and names for the cards of the Overview, the monthly report and Reconcile: listen whether they help.
     - Findings are triaged as in part 2.
  5. **Checklist and docs.** Walk the checklist of the index with evidence.
     - README, GETTING-STARTED (charts, goals, automatic allocation, accounts and home accounts, what is still missing), ARCHITECTURE 8 (phase 2 complete; the money ledger's phase as decided in C26), CLAUDE.md "Current phase: 3", not planned yet.
     - Check that GETTING-STARTED still says the migration tool (C23) stays until phase 6.
- **Open from earlier steps:** settle each before the phase closes, and tick them here.
  - [x] *The chip ran over its outline at 360 px* (found in step 32c, older than it; cosmetic). Accounts tab, "Balance history": beside a Reverse button the text "Recorded with other accounts" was wider than its chip. Fixed with the class `fintrack-wrapping-chip` in `Accounts/BalanceHistoryDialog.razor`. Measured at 360 and 1280 px, light and dark: the text is inside the outline, and the dialog does not scroll sideways.
  - [x] *"Tests on the newest MongoDB" (weekly job)* failed on 28 Dec 2026 in the manual run 52403597819, before any build: the container of `mongo:latest` had exited after its start.
    - *Ruled out:* a new version (the green scheduled run of the same day used the same image digest, MongoDB 9.0.9) and a slow start (the container was not running). Why it exited is not known: the action `start-mongo` stopped before it printed the container's log.
    - *Changed:* the action now stops as soon as the container has exited, and prints its state and log on every failure. It does not retry, so that a crash of a new server version stays visible. The start ran green on runners (below); the output on a failure is tested only against a stub `docker`.
    - *Closed* by two green runs started by hand on this branch (52855918724 and 52963332688), as the developer decided on 31 Dec 2026. Why the container exited that one time stays unknown.
    - *Before that decision:* look at the next scheduled run (Monday, 4 Jan 2027). If it is green, tick this; if it fails, the step's output now shows the container's state, exit code and log: find the cause from there. The run uses `main`, so this change must be merged before it.
  - [x] *"Add entry" loses the focus* (found in step 32d; accessibility). After Enter on "Review", and again after "Confirm and save", the pressed button is gone and the focus is on the body. The next Tab goes on in the form, but nothing takes a screen reader to "Check before saving". Possible fix: focus the heading. The two next-Tab assertions of the keyboard test in `Behaviour/` change with it.
  - [x] *The text after a lost answer* (found in step 32d). "Add entry" says "The server cannot be reached. Start it, then check again.", not that the entry may be saved already. Trying again is safe (one entry, tested). Decide whether the text should say so.
  - [x] *A page that hangs also hangs the end-to-end run* (found in step 32d; harness). A mutation that sent the page into an endless loop failed its test, but the clean-up then waited on the page without a limit (`Harness/BrowserSession.cs`, the check of `#blazor-error-ui`): 11 minutes, until the renderer was stopped by hand. In CI only the job's time limit would end it. Possible fix: a time limit on that check and on closing the browser.
- **Done when:** every item ticked with its evidence; the suite green on the final commit, after the last fix; the rehearsal reported by the developer, or skipped by the developer in writing; no open finding of the first kind.
- **Depends on:** all, 32b to 32d included. **Agent:** orchestrator; `test-writer` (part 2); `backend-implementer` (the switch in part 3); the developer (parts 3 and 4).

## Decided during the step

1. **The open items are fixed on this branch,** in one pull request with the script switch and the docs: they are listed work of this step. A fault that the exploratory session or the manual check finds gets its own `fix/` branch, as part 2 says.
2. **Focus:** when a page replaces its form by the summary, goes back, or starts again after a save, the focus goes to the page's `h1`, as it does after a navigation. "Add entry", "Record balances", "Pause plans", "Resume all" and "Allocate a payment" share the pattern, so all five change. The shared piece is `Shared/PageHeading.razor`, a plain `h1` with MudText's classes, because `MudText` gives no element to focus. After a refused save the focus stays as it was; the alert is announced.
3. **The text after a lost answer** says more on "Add entry": when `ApiClient.IsAnswerLost` holds, a line under the error says that the entry may be saved already, and that saving it again without changes does not save it twice. "Without changes" is needed: the Api refuses the same ID with other content (`entry.id_reused`). The general text of `client.api_unreachable` stays, because reads use it too. The line is not shown for a deposit that raises a limit: "Back" declines the raise, so the second request differs and is answered with `entry.id_reused` if the first one was written. Nothing is saved twice there either.
4. **Upgrade rehearsal: skipped by the developer** (30 Dec 2026, their answer to the orchestrator's question): `fintrack` holds no real data yet, so the comparison would prove almost nothing. The instructions and the switch stay for a later upgrade.
5. **`-IgnoreAdded`** counts a whole route that only the second file has like any other added property, but also names it (`added route: GET ...`). Such a line can mean a new plan or month and not a new field, so look at it. The name holds no amounts.
6. **A page that hangs:** each call of the browser's clean-up has a limit of 30 seconds, and a late call is reported with what did not answer (the page, for the check and the screenshot). A late close of the browser itself fails the fixture's clean-up. The limits cover the clean-up only: a test body that calls into a looping page can still wait, and there the CI job's time limit stays the last stop. When undoing an interception is late, that is a warning, so that it does not replace the test's own failure.
7. **The four findings of the checks are all fixed here** (31 Dec 2026, the developer's answer to the orchestrator's question): the overlap on "Resume plans", the test that fails around midnight, the total of the allocation that differs from the Overview's by rounding, and the wording of a paused plan.
8. **The allocation's total** converts the sum of each currency once, as the Overview does, over the buckets above zero. So the two totals are equal unless a bucket is below zero, which the Overview subtracts and the allocation leaves out. (Both leave out archived buckets.)
   - Each bucket's own conversion stays "its amount at the rate, rounded". The column can therefore differ from the total by minor units. Rejected: giving one bucket the difference, because its figure would then not follow from its amount and rate, which is hard to audit.
   - A share is computed from the unrounded conversions, so that the shares add up to 1 apart from their own rounding to six places, also for a currency whose minor unit converts to less than one of the reporting currency.
   - It replaces the rounding rule in item 5 of step 23; the rest of that item holds. No field changes; the total moves by minor units, and a share by its last digits, or by more where the amounts are only a few minor units. The donut is drawn from the shares, because tiny amounts can have a share and convert to 0,00.
   - Older than this and left: the Overview asks for the rate of every foreign currency with an active bucket, the allocation only for those that hold something. A missing rate of an empty currency leaves only the Overview without a total.
9. **A paused plan's own months** get a label on "Plans" and on the plan's page: "Plan months: from October 2026, no end". The status beside the amount can then not be read as a part of it. The journal's sentence stays as it is.
10. **The behaviour tests take "today" when a test starts,** in Europe/Warsaw, not when the fixture started, for what the app or the Api dates itself. The scenario keeps its refusal of a run that crosses midnight, because its figures belong to one day. A behaviour test that itself runs over midnight can still fail.
11. **The buttons on the cards of "Plans"** ran into each other at 360 px (found in the browser check, older than this step). They now wrap, as on "Buckets"; the cards of "Loans" with up to three buttons do too.
12. **The chart tooltips cut off at 360 px** (found in the second browser check, probably from step 24) are fixed here too (31 Dec 2026, the developer's answer to the orchestrator's question).
    - Cause: MudBlazor keeps the tooltip of a line or bar inside its chart, but centres a donut's on the slice, in one line of SVG text. Only the donut had the fault.
    - Below 1280 px the donut now has a tooltip of its own, HTML in a `foreignObject`, which wraps and stays inside the chart, without JavaScript. From 1280 px on MudBlazor's stays. Known and left: at 1280 px a name of one "W" and 59 "w" with an amount of 480 000 000,00 PLN still lost 8 px; a wider name loses more.
    - Found with it and fixed: a bucket name of one 60-character word widened the page, in the donut's legend and in the heading of a report's card. Other screens were not searched for this.
    - Seen and left: at 360 px the month labels of the line and bar charts overlap by up to 8 px when the amounts are in the millions or billions. With a net worth near 100 000 they do not (the smallest gap is 1 px).

## Upgrade rehearsal: instructions for the developer

It starts the old and the new build on a copy of your data and compares what both answer. Your `fintrack` database is only read, by the backup. Do all of it on one day: the answers include today's date. Paths are examples; `D:\Backups\FinTrack` is outside the repository.

1. Stop the app. Note the commit you have been using with your real data (`git rev-parse HEAD` before you update): it is `<old commit>` below.
2. Back up, then restore side by side:
   ```
   pwsh scripts/backup-local.ps1 -Destination "D:\Backups\FinTrack"
   pwsh scripts/backup-local.ps1 -Restore "D:\Backups\FinTrack\<folder it printed>"
   ```
   Without `-TargetDatabase` the copy gets a new name, `fintrack_restored_<yyyy-MM-dd_HHmm>`, and the script refuses if it exists. Use the name from its last line ("Restored into database ...") as `<copy>` below.
3. Get the old build next to the repository:
   ```
   git worktree add ..\FinTrack-old <old commit>
   Copy-Item src\Api\FinTrack.Api\local.settings.json ..\FinTrack-old\src\Api\FinTrack.Api\
   ```
4. Old build, in a **new** PowerShell window, in `..\FinTrack-old`:
   ```
   $env:Mongo__DatabaseName = '<copy>'
   $env:FxRates__BaseAddress = 'http://127.0.0.1:9/'; $env:FxRates__Timeout = '00:00:02'
   pwsh scripts/run-local.ps1
   ```
   The environment variable takes the place of the name in `local.settings.json`, only in this window. In a second window, in the repository: `pwsh scripts/dev/api-fingerprint.ps1 -Out D:\Backups\FinTrack\rehearsal-old.json`. Then stop the old build (Ctrl+C) and close its window.
5. New build: the same three lines of step 4 in another new window, in the repository on the new version. Then:
   ```
   pwsh scripts/dev/api-fingerprint.ps1 -Out D:\Backups\FinTrack\rehearsal-new.json -Days D:\Backups\FinTrack\rehearsal-old.json
   pwsh scripts/dev/api-fingerprint.ps1 -Compare D:\Backups\FinTrack\rehearsal-old.json D:\Backups\FinTrack\rehearsal-new.json -IgnoreAdded
   ```
   Expected: a line that starts with `equal`, with the count of added properties. Look at each `added route:` line under it (decision 5). `not equal` comes with a list of paths without values; send those paths, never the files.
   It covers settings, overview, buckets, plans, loans, accounts, the journal, today's reconciliation and every monthly report. It does not cover the charts, goals and allocation shares.
6. Look at the new build with real rates: stop it, run `Remove-Item Env:FxRates__BaseAddress, Env:FxRates__Timeout` in the same window (the database name stays set), start it again, and look at the Overview and every report. Only look; enter nothing. From here on the old build may no longer read the copy (step 31b).
7. Clean up: stop the app and close its window. Drop the copy, checking the name twice: `mongosh "mongodb://localhost:27017/<copy>?replicaSet=rs0" --eval "db.dropDatabase()"`. Then `git worktree remove ..\FinTrack-old --force` (it holds the copied settings file), and delete the two `rehearsal-*.json` files or keep them with your backups.

## Result (31 Dec 2026)

**Phase 2 is closed, as it is, by the developer's decision** (31 Dec 2026). The open items above are settled by decisions 2, 3 and 6, and the checklist of the index is ticked with its evidence.

**Manual check (part 4).** The developer began it and found no fault in the visible content and functions. The parts were not reported one by one, so a real phone, keyboard only, a screen reader and a CSV in Excel count as **not verified**. It raised questions about the main functionality: they get a stage of their own before phase 3 (index, "What comes next").

**Upgrade rehearsal:** skipped by the developer (decision 4).

**Docs (part 5):** README, GETTING-STARTED, ARCHITECTURE, DESIGN, DECISIONS and CLAUDE.md describe phase 2 as built, and GETTING-STARTED still says that the migration tool stays until phase 6. CONVENTIONS and LOCAL-SETUP were kept up by the earlier steps; this step did not read them again.

**Evidence**
- *Suite on a clean clone* of `c60c7dc`: total 18, passed 18, 7 min 18 s.
- *Exploratory session* (`test-writer`, 4 charters, 181,810 tokens as the harness counted them, over the box of about 150,000; 7 runs with tests, 4 more did not build): no fault. One question, left as it is: a plan paid elsewhere after "Review the summary" makes part of the saved split a prepayment without a warning. ARCHITECTURE 4.7 allows that.
  - Not reached: a loan repaid or a bucket archived between summary and confirm; `preselected`; "Resolve with an adjustment"; other report periods; reports at 360 px and in dark; the content of a JPY CSV; one currency without a rate today while the others have one.
- *Hand mutations:* `mutate.mjs`, 3 of 3 caught by `FinTrack.Web.Tests` (`LostAnswerHintKey` without the check of `Raise`, without `IsAnswerLost`; `IsAnswerLost` without `ServerError`). In a copy of the files with the end-to-end suite, 2 of 2 caught (no `FocusAsync` in `PageHeading`; `ShowStage` ignores `newProposal`).
- *By hand* on `fintrack_e2e_2step33_20261231000845` (dropped; the script refuses `2_step33`; live rates):
  - Row 15: each bucket has one colour on the Overview, donut, legend, table and history line; Unallocated is grey; light and dark.
  - Layout: form and summary of the five pages, the proposal, and the alert with its second line, at 360 and 1280 px, light and dark. No sideways scroll and no focus ring; one overlap, finding 1.
  - Row 11: the file has a BOM, `;`, decimal commas and the page's figures. **Excel is not installed here, so opening it in Excel is not checked,** nor Polish letters inside a CSV.

**Findings of the first round:** all four fixed (decisions 7 to 10).

**Second round, before its last changes** (content `fef60d2e926f`): `code-reviewer` approved with four MINOR findings, all fixed since. Browser check on `fintrack_e2e_2step33_20261231103006` (dropped; live rates):
- "Resume plans" and "Pause plans", 360 and 1280 px, light and dark: no caption runs into its label. At 360 px the gap is 4 px, and without the fix a 4 px overlap. One-line rows at 1280 px are unchanged.
- "Plans" and two paused plans' pages: "Plan months: from October 2026, no end"; the journal's text is unchanged.
- Overview and Allocation both 2 450,28 PLN, while the buckets' conversions add up to 2 450,27.
- Not reached: a bucket below zero, a missing rate, the allocation's CSV.
- On its last content (`d1ac43471263`): `code-reviewer` approved with two MINOR findings on wording in the docs, both fixed.
- *Browser check* on `fintrack_e2e_2step33_20261231115427` (dropped; live rates). "Plans" and "Loans" cards at 360 px, light and dark: the buttons wrap, none overlaps or leaves its card. The donut's arcs match the Api's shares within 0.0005; four buckets that convert to 0,00 each show as 25%. The CSV has the Api's figures; Overview and Allocation both 26 280,31 PLN. Fault: 4 of 6 tooltips cut off at 360 px (decision 12).
- *Hand mutations* with `mutate.mjs`: 4 of 4 caught (each bucket converted before the sum; shares from the rounded conversions; the filter "above zero" dropped; the donut drawn from amounts). The second is caught by one example test only.

**Third round** (content `757a7445d63f`: `verify.ps1` passed, total 5421, failed 0, skipped 21, Sonar 0 findings; `code-reviewer` approved, nothing open)
- The tooltip fix (decision 12) is built. `frontend-implementer` measured it in the browser on databases since dropped: every donut slice at 360, 600, 960, 1100 and 1279 px, with ordinary and very large amounts, inside the window and no sideways scroll; at 1280 px the one case of decision 12. Real touch taps opened 4 of 5 slices at 360 px; the fifth, 0,0%, is too thin. Line and bar tooltips at 360 px were sampled: after the change 3 of 12 points on each of two line charts and 6 of 24 bars, both ends included, all inside. Before it, the same bars and only the last point of each line were measured; their markup is unchanged. Not checked: a real phone.
- *Hand mutations* of `DonutTooltipPlacement` with `mutate.mjs`: 4 of 4 caught (no half chart width; no clamp; the two spaces swapped; the current culture for the numbers).

**CI on `c60c7dc`:** "Scheduled checks", run 52855918724, green: "End-to-end tests" total 18, passed 18 (the renderers of `BrowserSessionTests` ended in about 8 s); "Tests on the newest MongoDB" (9.0.9) total 5407, failed 0, skipped 21.

**CI on `f066950`** (the commit of rounds two and three): run 52963328299 green, total 5421. "Scheduled checks", run 52963332688: "End-to-end tests" total 18, passed 18; "Tests on the newest MongoDB" total 5421, failed 0, skipped 21. Its mutation jobs passed too.

**Known and left:** the tooltip at 1280 px and the month labels at 360 px (decision 12). "Resume all" has no focus test. After a refused save the focus can still be on the body.

- *Merged as PR #152 (`93086fc`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
