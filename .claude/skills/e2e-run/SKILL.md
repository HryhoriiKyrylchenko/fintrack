---
name: e2e-run
description: Run FinTrack end to end on a throwaway MongoDB database (run-local.ps1, Api :7071, Web :5180), seed or click through scenario rows, take UI screenshots, then clean up. Use when a plan step or task asks for an end-to-end check, a manual UI check, or screenshots of the running app.
---

# End-to-end run on a throwaway database

The real database `fintrack` holds the developer's data. **Never** read from it, write to it or drop it in a check.

## 1. Start

- Pick a throwaway name: `fintrack_e2e_<phase>_step<NN>` (for example `fintrack_e2e_2_step13`).
- Set the settings in the same PowerShell session, then start the script in the background:
  ```powershell
  $env:Mongo__DatabaseName = 'fintrack_e2e_2_step13'
  # offline rates, wherever rates do not matter to the check:
  $env:FxRates__BaseAddress = 'http://127.0.0.1:9/'
  $env:FxRates__Timeout = '00:00:02'
  pwsh scripts/run-local.ps1
  ```
- The script builds the Api and then the Web app, and waits until both answer: Api `http://localhost:7071/api/v1/...`, Web `http://localhost:5180`.
- Rider's Azurite on port 10000 is reused, never stopped.

## 2. Check

- Seed rows through the Api (`Invoke-RestMethod`; client-generated UUIDv7 IDs; amounts as strings). The scenario rows are in `docs/plans/stage-<phase>/scenario.md`.
- Count checks and report them as "N checks, all passing", or name each one that failed.
- UI: at 360 and 1280 px, light and dark:
  ```
  node scripts/dev/screenshot.mjs --url http://localhost:5180/<route> --out <scratchpad>/<name>.png --width 360 --theme dark --wait "<text>" [--click "a >> b"]
  ```
  The options are at the top of the script. Look at every screenshot. Screenshots stay in the scratchpad, never in the repository.
- Read the stored result back: through the Api (journal, state), or with mongosh against the throwaway database only.

## 3. Clean up (always, also after a failure)

- Stop the run with Ctrl+C, or stop the task or process you started (only your own).
- Drop the database: `mongosh "mongodb://localhost:27017/fintrack_e2e_2_step13?replicaSet=rs0" --quiet --eval "db.dropDatabase()"`. Check the name before running it: it must start with `fintrack_e2e_`.
- Check that ports 7071 and 5180 are free (`Get-NetTCPConnection -LocalPort 7071,5180 -State Listen`). Port 10000 is left alone.

## 4. Report

In the step's Result note, give the database name, the rows run, the check count, the widths and themes seen, and what was not checked.
