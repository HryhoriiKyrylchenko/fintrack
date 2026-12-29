# Step 33. Phase 2 verification and docs sync (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/33-phase-2-verification`. (Step 25 before the 13 Dec 2026 revision.)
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
  - [ ] *"Tests on the newest MongoDB" (weekly job)* failed on 28 Dec 2026 in the manual run 52403597819, before any build: the container of `mongo:latest` had exited after its start.
    - *Ruled out:* a new version (the green scheduled run of the same day used the same image digest, MongoDB 9.0.9) and a slow start (the container was not running). Why it exited is not known: the action `start-mongo` stopped before it printed the container's log.
    - *Changed:* the action now stops as soon as the container has exited, and prints its state and log on every failure. It does not retry, so that a crash of a new server version stays visible. Tested only against a stub `docker`, not yet on a runner.
    - *Left:* look at the next scheduled run (Monday, 4 Jan 2027). If it is green, tick this; if it fails, the step's output now shows the container's state, exit code and log: find the cause from there. The run uses `main`, so this change must be merged before it.
  - [ ] *"Add entry" loses the focus* (found in step 32d; accessibility). After Enter on "Review", and again after "Confirm and save", the pressed button is gone and the focus is on the body. The next Tab goes on in the form, but nothing takes a screen reader to "Check before saving". Possible fix: focus the heading. The two next-Tab assertions of the keyboard test in `Behaviour/` change with it.
  - [ ] *The text after a lost answer* (found in step 32d). "Add entry" says "The server cannot be reached. Start it, then check again.", not that the entry may be saved already. Trying again is safe (one entry, tested). Decide whether the text should say so.
  - [ ] *A page that hangs also hangs the end-to-end run* (found in step 32d; harness). A mutation that sent the page into an endless loop failed its test, but the clean-up then waited on the page without a limit (`Harness/BrowserSession.cs`, the check of `#blazor-error-ui`): 11 minutes, until the renderer was stopped by hand. In CI only the job's time limit would end it. Possible fix: a time limit on that check and on closing the browser.
- **Done when:** every item ticked with its evidence; the suite green on the final commit, after the last fix; the rehearsal reported by the developer, or skipped by the developer in writing; no open finding of the first kind.
- **Depends on:** all, 32b to 32d included. **Agent:** orchestrator; `test-writer` (part 2); `backend-implementer` (the switch in part 3); the developer (parts 3 and 4).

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
   Expected: `equal`. Anything else is a list of paths without values; send those paths, never the files.
   It covers settings, overview, buckets, plans, loans, accounts, the journal, today's reconciliation and every monthly report. It does not cover the charts, goals and allocation shares.
6. Look at the new build with real rates: stop it, run `Remove-Item Env:FxRates__BaseAddress, Env:FxRates__Timeout` in the same window (the database name stays set), start it again, and look at the Overview and every report. Only look; enter nothing. From here on the old build may no longer read the copy (step 31b).
7. Clean up: stop the app and close its window. Drop the copy, checking the name twice: `mongosh "mongodb://localhost:27017/<copy>?replicaSet=rs0" --eval "db.dropDatabase()"`. Then `git worktree remove ..\FinTrack-old --force` (it holds the copied settings file), and delete the two `rehearsal-*.json` files or keep them with your backups.
