# Step 32b. End-to-end suite: harness and first test (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/32b-e2e-harness`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C29](decisions.md#c29) (package, browser, what the suite is for).
The suite is built in three steps: this one (harness), [32c](32c-e2e-scenario.md) (the scenario), [32d](32d-e2e-behaviour.md) (UI behaviour, exploratory mode, skills).
- **Goal:** one command publishes the Api and the Web app, starts both on a throwaway database with invented rates, and drives them in a browser; the same runs weekly in CI.
- **Prove first, before building the rest** (stop and report if one fails):
  1. The published Api starts from its own folder with `func start --no-build --port <p> --cors <origin>` and settings from environment variables only. LOCAL-SETUP recommends `dotnet run` for the project; the published folder has no project. Fallback: `dotnet run --no-build` in `src/Api/FinTrack.Api`, which copies `local.settings.json` along, so the check in "Safety" below becomes the only guard. Ask before taking it.
  2. The published Web app starts when the server answers `/appsettings.json` with another `Api:BaseUrl` than the published file. Fallback: publish into a temporary folder and replace the file there.
  3. `Microsoft.Playwright` runs in an xunit.v3 4.0.4 test on Microsoft.Testing.Platform with the installed Edge (Windows) and Chrome (CI), and restore reports no advisory or licence problem.
- **What we do:**
  - **Project** `tests/FinTrack.E2E.Tests`, in `FinTrack.sln` (so the licence check and Dependabot see it).
    - Packages: `Microsoft.Playwright` (C29) and `MongoDB.Driver` (in use already; to drop the database). `FrameworkReference Microsoft.AspNetCore.App` for the two small servers below: part of the SDK, not a package.
    - No reference to a project under `src/`: the suite sees the app only from outside.
  - **Tests are explicit** (`[Fact(Explicit = true)]`, as `ReplaySpeedTests`), so a normal `dotnet test` skips them and starts nothing. Check that no fixture starts a process when its tests are skipped.
    - The harness's own logic (names, ports, rates, months) has normal fast tests. They also keep the project from being a run of zero tests, which Microsoft.Testing.Platform can report as exit code 8.
  - **`PublishedWebServer`:** Kestrel on a free port, static files from the published `wwwroot`, and `index.html` for any path without a file extension. It adds the content type for `.dat` (culture data) and answers `/appsettings.json` with the suite's Api address. A missing file with an extension is a 404, so a broken publish is seen. No package: `UseBlazorFrameworkFiles` would need one.
  - **`RateStub`:** Kestrel on a free port, answering the two requests `FrankfurterFxRateProvider` sends (`latest?base=EUR&symbols=...` and `<from>..<to>?base=EUR&symbols=...`) in the shape pinned by the recorded answers in `FinTrack.Shared.Infrastructure.IntegrationTests`.
    - Rates are invented, on business days only, one fixed value per calendar month: PLN per EUR 4.0000 in M-2, 4.2000 in M-1, 4.1000 in M; the other 13 currencies one constant each (CNY absent before 13 Jan 2000). `RateOn(date)` is the same function for tests that need an expected value.
    - Never a request to the real Frankfurter.
  - **`AppFixture`:** starts the stub, the Web server, then the Api; waits for `/api/v1/health` and the Web page; gives a Playwright context (`pl-PL`, `Europe/Warsaw`). It can restart the Api with other settings on the same database (offline rates).
    - The Api's process gets every setting explicitly: `AzureWebJobsStorage`, `FUNCTIONS_WORKER_RUNTIME`, `Mongo__ConnectionString` (from `FINTRACK_TEST_MONGO`), `Mongo__DatabaseName`, `FinTrack__LocalOwnerId` (a new GUID), `OutboxSweepSchedule`, `FxRates__BaseAddress`, `FxRates__Timeout`, and a host ID of its own so its timer does not share a lock with a running app.
    - Azurite: an answer on port 10000 is reused and never stopped. Otherwise the suite starts one with its data in a temporary folder and stops it.
  - **Safety, in the fixture itself** (the hook `bash-guard.mjs` sees only Claude's commands):
    - The database name is generated: `fintrack_e2e_suite_<UTC time>_<random>`. No setting or parameter can choose another one. One function checks the pattern `^fintrack_e2e_[a-z0-9_]+$` before the Api starts and again before the drop.
    - The server must be on this machine (loopback), and the database must not exist yet.
    - The published Api folder must hold no `local.settings*.json`; otherwise the fixture refuses to start.
    - Before the first write: `GET /api/v1/settings` answers 404 `settings.not_found`, and the generated database now has collections (the Api creates its indexes on the first request). If either is false, the Api is on another database: stop, write nothing.
    - Ports are free ones, never 7071 or 5180. The fixture never uses an app that is already running.
    - It stops only the processes it started, with their children (`Kill(entireProcessTree: true)`), and drops only its own database, also after a failure. A run that was killed can leave both behind; the script prints the name and process IDs at the start.
  - **`scripts/run-e2e.ps1 [-Filter <class>] [-SkipPublish]`:** publishes the Api and then the Web app (Release) into a folder under the temp folder, runs the explicit tests with `--explicit only`, and gives the exit code back. Traces, screenshots and the Api log go to `TestResults/e2e` (ignored by git). It has no database parameter.
    - On failure only: a Playwright trace and a screenshot per test. No video: it would need Playwright's own ffmpeg download.
  - **Every test fails** when the page shows `#blazor-error-ui` or logs an unhandled exception: a trimming fault appears there.
  - **First test, `TheAppStarts_AndTakesAnOpeningBalance`:** first-run settings, a bucket, an opening balance; the Overview shows `10 000,00`; a reload of a deep link (`/reports`) shows that page.
  - **CI:** a job `end-to-end` in `scheduled.yml` (weekly and `workflow_dispatch`; not in `ci.yml`, not a required check), on MongoDB 8.0 through `start-mongo`.
    - `ubuntu-latest` has Chrome, Edge and Node.js (checked 25 Dec 2026), but neither Core Tools nor Azurite: install both with npm at pinned versions.
    - Upload `TestResults/e2e` when the job fails, 7 days. It holds invented data only. The publish steps are copied from the Publish job.
  - **Docs in this step:** ARCHITECTURE 2.7 (the weekly suite beside CI's tests) and 11 (test libraries); a row in `docs/DECISIONS.md` (C29); CONVENTIONS (CI's weekly list, the command, the solution layout); `.claude/rules/tests.md` (the suite, its safety rules); CLAUDE.md (decisions C1 to C29, one command line); `Directory.Packages.props` with the licence comment.
- **Fast tests (not explicit):** `fintrack`, `fintrack_restored_2027-01-10_0900`, `Fintrack_e2e_x` and an empty name are refused, and a generated name passes; a non-loopback server is refused; ports 7071 and 5180 are never returned; a folder with `local.settings.json` is refused; the stub skips weekends and leaves out CNY before its first day; the Web server answers a deep link with `index.html` and a missing `.wasm` with 404.
- **What exists since workflow step W4** (skill `e2e-run`): `e2e-session.ps1` has the same safety rules in PowerShell (generated name, loopback, proof before the first write, stop before drop); read it before the fixture. It serves a step's own check on the development build; the suite does not use it, or its ports.
- **Hand mutations** (`scripts/dev/mutate.mjs`, which also takes files in `tests/`; the fast tests must catch them, as it does not see explicit tests): the name check accepts any prefix; the fallback also answers missing files; the drop is skipped after a failure.
- **Done when:** the first test passes locally and in a `workflow_dispatch` run of the branch; a forced failure leaves a readable trace; `dotnet test` on the solution shows the test as skipped and starts no process; after a run no process, port or `fintrack_e2e_suite_*` database is left; the size that the Playwright driver adds to the build output and the time it adds to a pull request's CI are recorded in the Result note.
- **Depends on:** 31b (the UI and the 15 currencies are final). It comes after 32 in order, because Stryker leaves mutated builds. **Agent:** `backend-implementer` on Opus, in two calls: (1) the three proofs, servers, fixture and fast tests; (2) script, first test, CI job. Docs by the orchestrator.

## Decided during the step

1. **Each test class gets its own app and database.** The first-run settings need a new database, and it costs one more start of the app per class (a whole run with one class took about 50 seconds without publishing).
2. **One of the fast tests uses MongoDB** (it creates and drops a `fintrack_e2e_suite_*` database): the drop and the refusal to drop are the most dangerous part of the harness, and the other integration projects need MongoDB too.
3. **The session file guards the drop.** `<database>.session.json` names the database and the process IDs. It is deleted last, and only when the database has no collections any more, so a drop that somebody removes from the fixture shows in the next explicit run.
4. **`tests/Common` is not linked into this project,** because it needs the kernel.
5. **The host ID is set with `AzureFunctionsWebHost__hostid`,** not `AzureFunctionsJobHost__id`. The ID in use was read from Azurite's lock names.
6. **The Api's environment is cleaned of inherited settings** (`Mongo*`, `FxRates*`, `AzureWebJobs*` and similar) before the suite's are set. Ports 7180 and 10000 to 10002 are refused as well as 7071 and 5180.
7. **CI runs `scripts/run-e2e.ps1`** instead of a copy of the publish steps, so there is one way to run the suite. npm 12 needs `--allow-scripts` for Core Tools.
8. **Core Tools is pinned at 4.16.1 in CI,** the version that ran locally, not the newest 4.17.0.
9. **PLN is 4.0000 in every month before M-2** as well. Weekends have no rates; public holidays do.

## Handover (28 Dec 2026, after phase 3)

**State:** phases 0 to 3 are done. Nothing of the step is committed yet (only the record of step 32 is). `verify.ps1` passed on content `b32f1047fcfe`: total 5349, failed 0, skipped 4, 0 warnings, Sonar 0 findings. **Next: phase 4** with `code-reviewer`, then the hand mutations, then phase 5.

**Built:**
- `tests/FinTrack.E2E.Tests`: `AppFixture`, `E2ETest`, `StartTests` (the first test), `HarnessTests` (58 fast tests), `Harness/` (servers, rate stub and rates, processes, database, ports, output, browser, cleanup).
- `scripts/run-e2e.ps1`; the job `end-to-end` in `scheduled.yml`; `Microsoft.Playwright` 1.66.1 in `Directory.Packages.props`; the project in `FinTrack.sln`.
- Docs: ARCHITECTURE 2.7 and 11, DECISIONS (C29), CONVENTIONS, LOCAL-SETUP (npm 12), `.claude/rules/tests.md`, CLAUDE.md, a comment in `ci.yml`, a note for step 33 (no `main` landmark).

**What the two implementer calls reported (the evidence for the reviewer):**
- Proof 1: the published Api started in its own folder without a build and with environment variables only; health 200, `GET settings` 404 `settings.not_found`, CORS preflight 204, collections in the named database. The host ID was read from Azurite's lock names.
- Proof 2: the trimmed Web app started with another `/appsettings.json`, in Edge.
- Proof 3: Playwright with xunit.v3 4.0.4 on Microsoft.Testing.Platform, with Edge; no vulnerable package, and CI's `nuget-license` command exits 0.
- A normal `dotnet test` starts nothing: it was run with the publish folder set, `TestResults/e2e` did not appear, and no Core Tools or Azurite ran afterwards.
- Explicit run through the script: total 1, passed, exit 0 (last run after the Sonar fixes, with `-SkipPublish`). With publish 1 min 16 s to 2 min 5 s; without it about 50 s.
- Forced failure (an expected amount changed, then undone): exit 2, a trace, a screenshot and the logs. The trace was opened in Playwright's viewer and showed the actions and the page.
- After a passing and a failing run: no suite process, port 10000 free, no `fintrack_e2e_suite_*` database, no session file. The random ports were not checked one by one. After a killed test host the script named what was left, and it was removed by hand.
- Checked live with temporary tests, since removed: a JavaScript error and a visible error bar each fail their test; the Api restarts offline on the same port; Azurite is reused, or started and stopped; without Core Tools on the PATH the run fails clearly and cleans up.
- Driver size: `.playwright` adds 110 MB per build configuration on Windows (96 MB is Node.js); about 160 MB is expected on Linux (not measured).

**Phase 4 so far (28 Dec 2026):** `code-reviewer` approved with 5 MINOR findings, all fixed (texts and docs only). `-Filter Nothing -SkipPublish` really ends with exit code 8. Five hand mutations, all caught: any name prefix (5 tests), the index for missing files (1), no cleanup after a failed start (1), the cleanup stops at a failed step (1), the drop although the Api may still run (1). Next: `verify.ps1` and a short second review, because the texts changed; then point 3 below.

**Left:**
1. `code-reviewer` on this content. No separate end-to-end run: the step changes no app behaviour, and the suite itself is the run.
2. Hand mutations with `mutate.mjs` against `tests/FinTrack.E2E.Tests`, the step's three: the name check accepts any prefix; the fallback also answers missing files; the drop is skipped after a failure.
3. After the push: start `scheduled.yml` on the branch (`gh workflow run scheduled.yml --ref stage-2/32b-e2e-harness`), wait for the job `end-to-end` only, then cancel the rest of that run (Stryker may take up to 90 minutes). The step is not done before this job passes.
4. Compare the duration of `Build and test` with the last run on `main`, for the Result note.

**Not verified yet:** Chrome, Linux and CI (also whether the runner's npm accepts `--allow-scripts`); a real unhandled Blazor exception (the text match is tested on a sample); `ProveDatabaseAsync` against an Api on another database; a converted figure (step 32c); the script's Ctrl+C path; the retry path when Azurite's folder is deleted.
