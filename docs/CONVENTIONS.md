# Conventions

The rules for each area of the code are in `.claude/rules/`, and Claude Code loads each file when matching files are worked on (`shell.md` always):

| File | Covers |
|---|---|
| `.claude/rules/backend.md` | `src/Shared`, `src/Budget`, `src/Accounts`, `src/Tools`, `src/Api`: commands, storage, FX, the write path, contracts, JSON, errors |
| `.claude/rules/web.md` | `src/Web`, `tests/FinTrack.Web.Tests` |
| `.claude/rules/tests.md` | `tests/`: names, helpers, fixtures, guard tests, pitfalls |
| `.claude/rules/entry-types.md` | every place that a new journal entry type touches, for Budget and Accounts |
| `.claude/rules/shell.md` | every session: shell, dotnet and file-editing pitfalls |

Procedures are skills in `.claude/skills/`: `finish-step` ("done means"), `fix-bug` (root cause first, with a failing test), `e2e-run` (end-to-end runs and screenshots on a throwaway database; its `scripts/` hold the session script, the check and browser helpers and the screenshot helper), `mutation-testing` (Stryker.NET and replay timing), `run-plan-step` (one plan step up to an open pull request, in a session started with `claude --agent orchestrator`) and `token-usage` (what the steps of a stage cost in Claude Code tokens and dollars); only the developer starts the last two. Hand mutations run with `scripts/dev/mutate.mjs <list.json>`, on a copy of the working tree in the temp folder. Two scripts in `scripts/dev/` serve the orchestrator: `step-context.mjs <step>` (preflight, the step, its decisions, the previous step's merge note) and `workflow-report.mjs <branch>` (how a step went, from the local logs). Rules that must never break are enforced, not written: `.claude/settings.json` holds deny rules and the hooks in `.claude/hooks/` (a guard that blocks known-wrong commands, among them Mongo tools on any database but a throwaway one, so never the real `fintrack` or a copy of it (a test fixture with a new database prefix adds it to the guard's list), and starting the Api without a `fintrack_e2e_*` database, and a check for CRLF, BOM and invisible characters after each edit, the gates before a push (`gate.mjs`: `scripts/dev/verify.ps1` passed and `code-reviewer` approved exactly this content; records in `.claude/state/`, a log of agent runs and gates in `.claude/metrics/`, both ignored by git), and the token log at the end of a session; self-test `node .claude/hooks/test-hooks.mjs`). Personal hooks and permissions go in `.claude/settings.local.json` (not committed). This file holds what is left: versions, CI, the less frequent commands and the solution layout. All of these files are binding, together with `CLAUDE.md`.

**Skills that do not load here** (plan 2c step 2). Every session reads the description of each skill on every turn, so `skillOverrides` in `.claude/settings.json` turns off those that this project does not use: most of the skills bundled with Claude Code, and those synced from claude.ai (`anthropic-skills:*`: Office files, PDFs, phone widgets, browser and desktop control). Of the bundled ones that Claude may start itself, `update-config`, `security-review` and `claude-api` stay on.
- An agent that needs one asks the developer, who decides. To turn it on, remove its line, or set `"on"` for one machine in `.claude/settings.local.json`; a new session then has it.
- Connectors are personal: each developer turns them off with `/mcp`, or all of those from claude.ai with `disableClaudeAiConnectors` in `.claude/settings.local.json`.

## Versions and packages

- `Directory.Packages.props` is the only list of versions. Versions are central, each with its licence comment, and projects reference packages without a version.
- The SDK is in `global.json` (roll forward within the feature band). The local tools (Stryker.NET, nuget-license) are in `dotnet-tools.json`.
- The Microsoft packages stay on the .NET 10 line. Tests run on xunit.v3 with Microsoft.Testing.Platform.
- Dependabot (`.github/dependabot.yml`) proposes patch and minor updates weekly, each version at the earliest 7 days after its release (`cooldown`); security updates do not wait.
  - Merge one only with CI green. Its `Licences` job checks every package, transitive ones included, against `.github/allowed-licences.json`.
  - For a MudBlazor update, merge only after the UI check.
- A new package or a major version is a decision of its own, recorded in `docs/DECISIONS.md`.

## CI

- **On every pull request and every push to `main`** (`.github/workflows/ci.yml`, with a MongoDB 8.0 single-node replica set):
  - `Repository checks`: the self-test of the Claude Code hooks, and `scripts/dev/hygiene.mjs --ci` over every commit of the pull request; on `main`, over what the last merge brought in. With `--ci` the checks for the developer's own address and home folder are skipped ("local only"): a runner does not know them.
  - `scripts/dev/guidance-check.mjs` in the job `Build and test`: the frontmatter of agents, skills and rules, the agents named in pending plan steps, the paths and type names in backticks in agents and rules, and the relative links of every `*.md`. A new frontmatter field or tool of Claude Code is added to the lists at the top of the script.
  - `dotnet build FinTrack.sln --configuration Release`, then `dotnet test --solution FinTrack.sln --configuration Release --no-build`.
  - Parallel jobs: `Publish` (the Api and the Web app; artifacts on `main`) and `Licences` (every package, transitive ones included, against `.github/allowed-licences.json`, with the local tool `nuget-license`).
  - `End-to-end tests`: the end-to-end suite on the published apps in Chrome, in parallel (traces, screenshots and the Api log as an artifact when it fails). Not a required check until a stage has passed without false alarms (plan 2c E25). A failure on `main` shows only as a red run; no issue is opened for it.
  - Actions are pinned to commit SHAs, and Dependabot updates them.
  - CI builds Release only. Before a push, `scripts/dev/verify.ps1` also builds Debug once: through the Sonar check, which fails on every compiler or analyzer warning, or by itself when the Sonar check has nothing to build.
- **Weekly** (`.github/workflows/scheduled.yml`, Mondays and on demand; it never blocks a merge):
  - vulnerable packages;
  - the suite on the newest MongoDB;
  - the explicit tests (live Frankfurter, and replay timing in the run summary);
  - a restore of a backup (`scripts/dev/test-backup.ps1`): a filled throwaway database is backed up with `backup-local.ps1`, restored beside it and compared byte for byte, with the indexes. The MongoDB Database Tools and mongosh are installed from MongoDB's servers at fixed versions with checksums, which are updated by hand (Dependabot does not see them);
  - the random histories and properties of `FinTrack.Budget.Domain.Tests`, `FinTrack.Budget.Application.Tests`, `FinTrack.Budget.Infrastructure.IntegrationTests`, `FinTrack.Accounts.Domain.Tests` and `FinTrack.Accounts.Application.Tests` with `CsCheck_Time` of 180 seconds for each, which replaces a test's own `iter`; a failure prints the seed in the job log. The properties of the Shared and Web test projects are not part of it;
  - Stryker per project (reports as artifacts);
  - when a job failed on `main`, the last job opens the issue "Scheduled checks are failing", or adds a comment to it while it is open (`scripts/dev/weekly-issue.mjs`, no AI). Nothing closes the issue by itself: close it when the cause is fixed. A new job goes into the `needs` of that last job.
- **Code scanning** (`.github/workflows/codeql.yml`, advanced setup; GitHub's default setup is off because it cannot scan hidden folders): CodeQL on every pull request, on push to `main` and weekly, for Actions, C# and JavaScript. The JavaScript scan lists its folders in `.github/codeql/javascript.yml`, `.claude/` included; a new folder with JavaScript outside them must be added there.
- MongoDB start for both workflows: `.github/actions/start-mongo`. Security reports: `SECURITY.md` (private vulnerability reporting).

## Commands beyond the daily ones in `CLAUDE.md`

```
pwsh scripts/backup-local.ps1 -Destination <folder> [-Database fintrack] [-Keep 10]
                                # mongodump into <folder>\yyyy-MM-dd_HHmm (needs MongoDB Database Tools; folder outside the repo,
                                # or FINTRACK_BACKUP_DIR); repeats while a ledger head changes; keeps the newest N of its own folders
pwsh scripts/backup-local.ps1 -Restore <backup folder> [-TargetDatabase <name>]
                                # default: into a new <db>_restored_<time>; an existing target only after typing its name, Api stopped
pwsh scripts/dev/test-backup.ps1 [-ChangeRestored Document|Index]
                                # the weekly restore test: fills a fintrack_e2e_backup_* database through the Api's integration tests,
                                # backs it up, restores it beside it, compares, drops both. -ChangeRestored alters the copy, so it must fail
dotnet run                      # from src/Api/FinTrack.Api: builds and starts the Functions host on :7071 (Core Tools' recommended way for .NET isolated); needs local.settings.json (copy local.settings.example.json) and Azurite
dotnet run                      # from src/Web/FinTrack.Web; http://localhost:5180 (the Api allows this origin)
pwsh scripts/dev/sonar-check.ps1 [-All] [-Summary] [-Rule S3358,S6966] [-Base main] [-Download]
                                # Sonar's C# rules on the files that differ from main (-All: every file); part of the skill finish-step.
                                # Only the rules the analyzer enables by default run. Exit code 2: it did not run, or the Debug build has
                                # an error or a warning that is not a Sonar rule (in any file).
                                # Builds into its own folder under the temp folder. The analyzer is a local tool taken from the NuGet cache
                                # (-Download fetches it), never a package reference: its licence is not permissive
pwsh scripts/run-e2e.ps1 [-Filter <class>] [-SkipPublish]
                                # the end-to-end suite (plan 2 C29): publishes the Api and the Web app into the temp folder, starts both on a
                                # generated fintrack_e2e_suite_* database with invented rates, drives them in the installed Edge or Chrome,
                                # then stops and drops everything. Traces and logs: TestResults/e2e. Rules: .claude/rules/tests.md
dotnet tool restore             # once: installs the local tools of dotnet-tools.json (Stryker.NET)
                                # mutation testing and replay timing: skill mutation-testing; results in docs/testing/test-audit.md
```

## Solution layout

Only what the folder tree does not show:

- `src/Shared/FinTrack.Shared.Kernel`: Money, Currency, Result helpers, IDs, IClock, YearMonth, and the document, event and ledger abstractions. One package (FluentResults).
- `src/Shared/FinTrack.Shared.Infrastructure`: the MongoDB adapter, the outbox dispatcher and the mediator pipeline behaviours.
- Each context has four projects: `Domain`, `Application`, `Infrastructure`, `Contracts`.
  - `Contracts` holds the read queries as mediator messages, their DTOs (V1) and the HTTP request bodies. Its packages are Mediator.Abstractions and FluentResults.
  - Budget: `src/Budget/FinTrack.Budget.*`. Accounts (from plan 2 step 16, ARCHITECTURE 14): `src/Accounts/FinTrack.Accounts.Domain`, `.Application`, `.Contracts`, `.Infrastructure`, with the same rules; each context's Application references only the other's Contracts.
  - Investments is created in phase 3 and Integrations in phase 5, never earlier.
- `src/Tools/` (from plan 2 step 18): console tools in the guard role `Tool` (ARCHITECTURE 2.2, plan 2 C23). They may reference `MongoDB.Driver`, `FinTrack.Shared.Infrastructure` and each context's Infrastructure; no project references them. `src/Tools/FinTrack.Tools.Migrate` holds the one-time migration `accounts-from-budget`, kept until phase 6.
- `src/Api/FinTrack.Api`: the Azure Functions app, with folders per context. `src/Web/FinTrack.Web`: Blazor WASM.
- Test projects per context mirror Budget's: `tests/FinTrack.Accounts.Domain.Tests`, `tests/FinTrack.Accounts.Application.Tests` (with `AccountsModelTests`) and `tests/FinTrack.Accounts.Infrastructure.IntegrationTests` (from plan 2 step 16); the Accounts Api tests are in `tests/FinTrack.Api.IntegrationTests`, folder `Accounts/` (from step 17). The migration tool's tests are in `tests/FinTrack.Tools.IntegrationTests` (from step 18).
- `tests/FinTrack.E2E.Tests` (from plan 2 step 32b): the end-to-end suite and its harness (`Harness/`: the servers, the rate stub, the processes, the database; `Pages/`: helpers that find elements by role and label; `Scenario/`: the rows of plan 2's `scenario.md`; `Behaviour/`: UI behaviour that only a browser shows; `Explore/`: exploratory sessions, ignored by git). It references no project under `src/`, so it sees the app only from outside.
- `tests/Common/`: test helpers linked into the test projects, except `FinTrack.E2E.Tests` (they need the kernel). It is not a project.
- The integration test projects run against a real MongoDB. `FinTrack.Web.Tests` holds plain unit tests of the Web app's non-UI code, with no UI test library.
- `scripts/`: PowerShell 7 scripts. Helpers used only by Claude Code live in the skill that uses them (`.claude/skills/<skill>/scripts/`).
- `infra/`: Bicep (cloud phase).
- Docs: `docs/ARCHITECTURE.md` (the specification, the source of truth), `docs/DECISIONS.md` (the decision log), `docs/DESIGN.md` (UI rules), `docs/LOCAL-SETUP.md`, `docs/GETTING-STARTED.md` (using the app, where data lives, backups), `docs/plans/` (an index per stage, with a folder of step files) and `docs/testing/` (test audits: mutation scores, survivors, replay timing).

`FinTrack` is an internal working name and namespace prefix, not a product name.
