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
- **Hand mutations:** the name check accepts any prefix; the fallback also answers missing files; the drop is skipped after a failure.
- **Done when:** the first test passes locally and in a `workflow_dispatch` run of the branch; a forced failure leaves a readable trace; `dotnet test` on the solution shows the test as skipped and starts no process; after a run no process, port or `fintrack_e2e_suite_*` database is left; the size that the Playwright driver adds to the build output and the time it adds to a pull request's CI are recorded in the Result note.
- **Depends on:** 31b (the UI and the 15 currencies are final). It comes after 32 in order, because Stryker leaves mutated builds. **Agent:** `backend-implementer` on Opus, in two calls: (1) the three proofs, servers, fixture and fast tests; (2) script, first test, CI job. Docs by the orchestrator.
