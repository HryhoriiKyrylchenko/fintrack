---
name: e2e-run
description: Run FinTrack end to end on a throwaway MongoDB database (run-local.ps1, Api :7071, Web :5180), seed or click through scenario rows, take UI screenshots, then clean up. Use when a plan step or task asks for an end-to-end check, a manual UI check, or screenshots of the running app.
---

# End-to-end run on a throwaway database

The real database `fintrack` and its restored copies (`fintrack_restored_*`) hold the developer's data. **Never** read from them, write to them or drop them in a check. The hook `.claude/hooks/bash-guard.mjs` blocks Mongo tools that name any database but a throwaway one (`fintrack_e2e_*` and the test fixtures' prefixes) or pick databases with a wider filter, and starting the Api unless the same command sets `Mongo__DatabaseName` to a `fintrack_e2e_*` name.

## 1. Start

- Before you start, make sure no build or test run is in progress (CS2012), and that no agent is about to build.
- Pick a throwaway name: `fintrack_e2e_<phase>_step<NN>` (for example `fintrack_e2e_2_step13`).
- Start the script from the repository root **with `run_in_background`**, not with a detached `&`, and redirect its output to a log in the scratchpad:
  ```powershell
  $env:Mongo__DatabaseName = 'fintrack_e2e_2_step13'
  # offline rates, wherever rates do not matter to the check:
  $env:FxRates__BaseAddress = 'http://127.0.0.1:9/'
  $env:FxRates__Timeout = '00:00:02'
  pwsh scripts/run-local.ps1 *> <scratchpad>/run-local.log
  ```
- The script builds the Api and then the Web app, and waits until both answer: the Api at `http://localhost:7071/api/v1/...`, the Web app at `http://localhost:5180`.
- To wait for it, start a **second** background command that loops on grep over the log until the line "FinTrack is running" appears, or "Build FAILED", or a non-zero error count. Never match the bare word "error", and never poll the log yourself.
- Rider's Azurite on port 10000 is reused, never stopped.

## 2. Check

- Write the checks as a script file in the scratchpad: a `.ps1` with helpers such as `Invoke-Api`, `Test-That`, `Get-Journal`. Copy earlier steps' scripts if they still exist; never edit them in place.
  - Seed rows through the Api with `Invoke-RestMethod`. IDs are client-generated UUIDv7, and amounts are sent as strings.
  - The scenario rows are in `docs/plans/stage-<phase>/scenario.md`.
  - PowerShell quirks: an `application/problem+json` body comes back from `Invoke-WebRequest` as bytes; its code is in `code` and its parameters in `params`.
- A failing check may be the script's own fault. Read every failure, and the passes too, before trusting them. Report them as "N checks, all passing", or name each one that failed.
- UI: **check figures and behaviour as text, and use screenshots for layout only.**
  - *As text* (figures, labels, which buttons exist, what a flow leads to): read the page with `--eval` after `--wait` and `--click`, and compare the printed value with the expected one in the check script. Text is exact; a figure read from an image can be misread. One width and theme is enough.
    - Formatted amounts may hold no-break spaces, so collapse white space first: `--eval "document.querySelector('.mud-main-content').innerText.replace(/\s+/g, ' ')"`. Narrow the selector to the part being checked, to keep the output short; an open dialog is outside it (`.mud-dialog`). A wrong selector prints `undefined`, not an error, so treat `undefined` as a failed check.
    - The script still needs `--out` and writes a file; do not open it for a text check.
  - *As screenshots* (overflow, alignment, overlap, contrast, theme): a few key states of each changed page, at 360 and 1280 px, in light and dark. Text does not show these faults.
  - A UI step needs both: passing text checks do not replace the screenshots.
- The command:
  ```
  node .claude/skills/e2e-run/scripts/screenshot.mjs --url http://localhost:5180/<route> --out <scratchpad>/<name>.png --width 360 --theme dark --wait "<text>" [--click "a >> b"]
  ```
  - The options are at the top of the script (`scripts/screenshot.mjs` in this skill's folder). `--click` chains clicks to drive a flow through dialogs.
  - Look at every screenshot taken for layout.
  - Screenshots stay in the scratchpad, never in the repository.
- Read what was stored. Use the Api (journal, state), and mongosh against the throwaway database only, for the groups and entry types actually written.

## 3. Clean up (always, also after a failure)

- Stop the app: find the pwsh process whose command line contains `run-local.ps1` (`Get-CimInstance Win32_Process`) and run `taskkill /PID <pid> /T /F`. The background command then reports exit 1; that is expected.
  - Stop only processes you started.
- Drop the database:
  ```
  mongosh "mongodb://localhost:27017/fintrack_e2e_2_step13?replicaSet=rs0" --quiet --eval "db.dropDatabase()"
  ```
  Check the name first: it must start with `fintrack_e2e_`.
- Check that ports 7071 and 5180 are free (`Get-NetTCPConnection -LocalPort 7071,5180 -State Listen`). Leave port 10000 alone.

## 4. Report

In the step's Result note, give:
- the database name;
- the rows run and the number of checks;
- the widths and themes seen;
- that the app was stopped with taskkill;
- what was not checked.
