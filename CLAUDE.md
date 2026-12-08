# CLAUDE.md

Guidance for Claude Code in this repository.

Details that only some tasks need are in `docs/CONVENTIONS.md`. Read the parts the task touches:

| Read | When the task touches |
|---|---|
| `docs/CONVENTIONS.md` "Back end" | anything in `src/` outside the Web app: Budget, kernel, storage, JSON, errors, functions, accounts, reports |
| `docs/CONVENTIONS.md` "Web" and `docs/DESIGN.md` | anything in `src/Web/FinTrack.Web` |
| `docs/CONVENTIONS.md` "Tests and verification" | writing tests, finishing a step (done means, end-to-end runs, pitfalls), backups, mutation testing, replay timing |
| `docs/CONVENTIONS.md` "Solution layout" | adding a project or a top-level folder |
| `docs/CONVENTIONS.md` "Tests and verification", **Versions** | adding or updating a package |
| `docs/plans/stage-<phase>-plan.md` | any plan step |

## Project

FinTrack (internal working name) is a personal finance tracker: budget planning with buckets, contribution plans and self-loans, plus investment buckets (crypto first, then stocks/ETFs). Manual entry first, read-only imports later. Fully serverless, runs entirely on a local machine, cloud deployment optional. Public open-source repository, licensed AGPL-3.0 (see `LICENSE`).

**The full specification is `docs/ARCHITECTURE.md`. Read it before designing or changing behaviour.** If a task conflicts with it, stop and say so instead of guessing. When a decision changes, update that file (including its decision log) in the same change.

## Communication

- Everything is in English: conversation, code, identifiers, comments, commit messages and docs.
- Keep replies short. Lead with the result. Ask at most one question at a time, and only when a wrong guess would be costly.
- Personal preferences of the current developer, if any, are in `CLAUDE.local.md` (not committed).

## Stack

- .NET 10 (LTS), C#, nullable enabled, warnings as errors.
- Code style: `.editorconfig` in the root is binding and enforced in the build. `Directory.Build.props` sets `EnforceCodeStyleInBuild` and `GenerateDocumentationFile` to `true` (the second is needed for the unused-usings rule; missing XML comments are switched off in `.editorconfig`). Line endings are LF (`.gitattributes`). Naming is enforced in the build too (IDE1006): private fields camelCase without a prefix (`clock`, not `_clock`), constants and `static readonly` fields PascalCase, interfaces `I…`, type parameters `T…`.
- Back end: Azure Functions, isolated worker model. Front end: Blazor WebAssembly.
- `Mediator` (the source-generated library by Martin Othamar, MIT) for commands and queries (CQRS). **Do not use MediatR**: its current versions are commercially licensed. FluentResults-based `Result` for outcomes, FluentValidation for input.
- UI components: MudBlazor. Visual rules are in `docs/DESIGN.md`.
- MongoDB with the official .NET driver. Local: single-node replica set. Cloud: MongoDB Atlas.
- Tests: xUnit, Shouldly for assertions (**not FluentAssertions**: version 8 and later need a paid licence for commercial use), CsCheck for property-based tests, integration tests against a real local MongoDB.
- External data, always behind interfaces and cached, never called from Domain: Frankfurter API for fiat FX rates (`IFxRateProvider`), CoinGecko Demo API for crypto prices (`IPriceProvider`).
- Currencies: each bucket has its own currency; the user's `ReportingCurrency` is a switchable setting; crypto is valued in USD.
- Cloud target (later): Azure Functions Flex Consumption, Azure Static Web Apps, MongoDB Atlas, Microsoft Entra External ID for login (code stays provider-neutral: standard OIDC and JWT validation only). Do not use Cosmos DB.

## Architecture rules (do not break)

1. **Serverless only.** One Function App (`FinTrack.Api`) with many small functions. Never add a long-running ASP.NET host or background service.
2. **A function is thin**: parse input → `mediator.Send` → map `Result` to a response. No business logic in `FinTrack.Api`.
3. **Context isolation**: a context may reference another context's `Contracts` project only. Never its Domain or Infrastructure. No shared collections, no cross-context queries.
4. **Dependencies point inward**: Domain has no references to infrastructure, MongoDB, Functions or the mediator library. Application depends on Domain. Infrastructure implements Application interfaces. **The database engine stays replaceable** (`docs/ARCHITECTURE.md` 2.2): MongoDB types, BSON, query syntax and MongoDB-only features (aggregation pipelines, change streams) stay inside the Infrastructure projects, behind `ILedger`, the context's store interface or another abstraction whose guarantees are stated by its contract, not inherited from MongoDB. A move to another engine is a one-time migration proven by replay, never a runtime switch.
5. **Journal is append-only.** Never update or delete a journal entry. Corrections are reversal entries.
6. **Journal is the source of truth; state is derived by replaying it** through one state builder per context. Do not add stored projections or caches yet: they are a planned optimization, added only when measurements require it.
7. **One transaction per command**, through `ILedger` (kernel): journal entries + changed mutable documents of that context + `LedgerHead.Version` increase (one document per owner and context, checked for the expected value) + outbox events (+ the handled-event record for event handlers). Read the version **before** loading the journal, and again after the documents (`BudgetStateLoader`): a changed version means a commit landed between the reads, so read again. Version conflict → reload and retry, so a handler has no side effects before its commit.
8. **Cross-context communication** goes through the transactional outbox with idempotent handlers. No queue until the app is split.
9. **Every document has** `Id` (UUIDv7; client-generated for what a user creates, server-generated for documents the system creates itself, such as a `LedgerHead` or `Unallocated`), `OwnerId`, `SchemaVersion`. Mutable documents also have `Version`, `CreatedAt`, `UpdatedAt`; append-only documents (journal, outbox, processed events) have `RecordedAt` instead. **Every query and write is filtered by `OwnerId`.** Two documented exceptions: the outbox sweep timer, which reads pending messages of all owners and handles each under its own `OwnerId`; and reference data shared by all owners (FX rates, later prices) in `ref_` collections, which has no `OwnerId` and never holds owner data.
10. **Money**: always the `Money` type (`decimal` + currency). Never `double` or `float`. Never add different currencies without an explicit conversion.
11. **Time**: use `IClock` (UTC, whole milliseconds, because instants are stored as BSON dates). No `DateTime.Now` / `UtcNow` in Domain or Application. Entries carry `OccurredOn` and `RecordedAt`.
12. **Business rule failures return `Result.Fail`**, not exceptions. Exceptions are for bugs and infrastructure faults.
13. **Imports and any automated source create drafts**; only a user confirmation writes to the journal.
14. **The repository is public.** Never commit financial data, database dumps, secrets, API keys or connection strings. Use user secrets and environment variables. Keep `local.settings.json` out of git; maintain `local.settings.example.json`. Tests, fixtures, seed data, screenshots and docs use invented numbers only; public reference data (central-bank FX rates, later public prices) may be used as published, since it says nothing about an owner.

## Domain invariants

The list in `docs/ARCHITECTURE.md` section 7 is binding. The most important:

- `Available` of a savings bucket is never negative.
- `Available = NetContributed − OutstandingPrincipal`.
- A repayment never exceeds outstanding principal. Repayments are not income.
- Plan shortfalls are computed and are not loans.
- Allocation splits sum exactly to the payment.
- State always comes from the journal.

Any new domain behaviour needs tests for the invariants it touches. A new Budget command also joins the model test (`tests/FinTrack.Budget.Application.Tests/Histories/BudgetModelTests.cs`), so it runs in random histories with every other command.

## Planned later: AI agents (do not build yet)

Phase 7 adds an `Insights` context with AI agents (portfolio explanations, questions, market and asset research). See `docs/ARCHITECTURE.md` section 12. Until then:

- Do not add any LLM SDK, agent framework or AI code.
- Do keep every context's read-only summary queries in its `Contracts` project with stable, documented DTOs. They are the future agent tools.
- Agents will be read-only: they never write to the journal and can only create drafts with `Source = Agent:<name>` for the user to confirm. Do not design anything that would need an agent to write directly.

## How to work

- Work in small vertical slices: domain + handler + function + test, one use case at a time.
- **Domain first, tests first.** Write the domain test, then the domain code, then the handler, then the function, then UI.
- Follow the phases in `docs/ARCHITECTURE.md` section 8. Do not implement items tagged `[P2]`, `[Later]` or listed as out of scope unless asked. Do leave the extension points the spec describes.
- Do not add libraries, projects or patterns beyond this file and `docs/CONVENTIONS.md` without asking.
- **Licences**: the project is AGPL-3.0; dependencies must use permissive open-source licences (MIT, Apache-2.0, BSD). Before proposing any package, check its current licence and say what it is. Never add a package that needs a paid or copyleft licence for commercial use. One accepted exception, for fonts only: Inter, self-hosted under OFL-1.1.
- **Git workflow**: `main` is protected. Each plan step is one branch (`stage-<phase>/NN-short-name`, for example `stage-1a/12-read-contracts`) and one pull request, merged by the developer only when CI is green. Never commit to `main` directly.
- Small commits with conventional messages (`feat:`, `fix:`, `test:`, `docs:`, `refactor:`).
- The step-by-step plan for the current stage is in `docs/plans/`. Tick a step when its pull request is merged.
- UI work follows `docs/DESIGN.md`: use its theme tokens, never hard-coded colours in components.
- **Deferred is not dropped.** Everything in the spec stays planned; simplifications in early phases are steps, so keep the extension points and do not design them away.
- Prefer clarity over cleverness: this is financial code and must be easy to audit.
- Before saying a task is done: build, run the tests, and state what was verified and what was not.

**Current phase: 2 (Budget extensions).** Plan: `docs/plans/stage-2-plan.md` (approved 6 Dec 2026; decisions C1 to C20; steps on branches `stage-2/NN-short-name`): stage 2a is steps 1 to 14, stage 2b steps 15 to 25. Period snapshots and stored projections only when measured replay requires them (C9).
Stage 0, phase 1a and phase 1b are complete; `docs/plans/stage-0-plan.md`, `docs/plans/stage-1a-plan.md` and `docs/plans/stage-1b-plan.md` record what exists and why (1a: D1 to D17; 1b: B1 to B23; every later decision in `docs/ARCHITECTURE.md`'s decision log). How to use the app: `docs/GETTING-STARTED.md`.

## Commands

Fill in exact scripts as they are created; keep this section current.

```
pwsh scripts/check-prereqs.ps1  # local prerequisites and MongoDB replica-set state (docs/LOCAL-SETUP.md)
pwsh scripts/run-local.ps1      # Azurite + Api (func, :7071) + Web (:5180); builds Api then Web, then starts both with --no-build (no CS2012 race); creates local.settings.json if missing; Ctrl+C stops all
dotnet build
dotnet test                     # Microsoft.Testing.Platform runner (set in global.json)
dotnet test --project <path>    # one test project; MTP mode needs --project, not a bare path
                                # integration tests need MongoDB: FINTRACK_TEST_MONGO, default mongodb://localhost:27017/?replicaSet=rs0
node scripts/dev/screenshot.mjs --url <url> --out <png> [--width 360] [--theme dark] [--wait <text>] [--click "a >> b"]
                                # headless Edge/Chrome screenshot for UI checks (options at the top of the script)
```

- **As CI runs it** (`.github/workflows/ci.yml`, MongoDB 8.0 single-node replica set): `dotnet build FinTrack.sln --configuration Release`, then `dotnet test --solution FinTrack.sln --configuration Release --no-build`; parallel jobs: `Publish` (the Api and the Web app; artifacts on `main`) and `Licences` (every package, transitive included, against `.github/allowed-licences.json`, with the local tool `nuget-license`). Actions are pinned to commit SHAs (Dependabot updates them). A step builds Debug and Release with 0 warnings before it is reported done.
- **Weekly** (`.github/workflows/scheduled.yml`, Mondays and on demand; never blocks a merge): vulnerable packages, the suite on the newest MongoDB, the explicit tests (live Frankfurter, replay timing in the run summary), Stryker per project (reports as artifacts). MongoDB start for both workflows: `.github/actions/start-mongo`. Dependabot: `.github/dependabot.yml` (the `Licences` job checks every update). Security reports: `SECURITY.md` (private vulnerability reporting).

Backups, `dotnet run` per project, mutation testing and replay timing: `docs/CONVENTIONS.md` "Tests and verification".

Local prerequisites: .NET SDK, Azure Functions Core Tools, MongoDB Community 8.0 or later running as a single-node replica set, Node.js and Azurite. Setup: `docs/LOCAL-SETUP.md`. Docker is optional, never required (`docker-compose.yml`).

## Agents

Project agents in `.claude/agents/` add FinTrack knowledge to the global ones in `~/.claude/agents/`; one with the same name replaces the global agent in this repository.

`budget-ledger` (Budget write path and replayed state) runs on sonnet; for a complex (C) step the orchestrator passes `model: "opus"` in the Agent call, which overrides the file. When a review of a sonnet run reports a CRITICAL finding, or the same MAJOR finding twice, the fix is rerun with `model: "opus"` instead of going to `senior-implementer`. `frontend-implementer` (Web) runs on sonnet; `code-reviewer` (every change, read-only) and `planner` (stage plans; it holds the rules for assigning agents) on opus.

The global `implementer`, `senior-implementer`, `scaffolder`, `test-writer` and `debugger` are used as they are; this file and `docs/CONVENTIONS.md` give them the project knowledge.

- Bugs and failing builds or tests → `debugger`; it stops and reports when the fix touches an invariant or the write path, and the fix goes to `budget-ledger`.

Planned later, not yet created: an Investments specialist with the phase 3 plan; nothing for cloud, auth or deployment before phase 6.
