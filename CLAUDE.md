# CLAUDE.md

Guidance for Claude Code in this repository.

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

## Solution layout

```
src/
  Shared/FinTrack.Shared.Kernel           Money, Currency, Result helpers, IDs, IClock, YearMonth, document, event and ledger abstractions
  Shared/FinTrack.Shared.Infrastructure   MongoDB adapter, outbox dispatcher, mediator pipeline behaviours
  Budget/FinTrack.Budget.Domain
  Budget/FinTrack.Budget.Application
  Budget/FinTrack.Budget.Infrastructure
  Budget/FinTrack.Budget.Contracts        read queries as mediator messages, their DTOs (V1) and HTTP request bodies; packages: Mediator.Abstractions, FluentResults
  Investments/...                         same four projects (created in phase 3)
  Integrations/...                        same four projects (created in phase 5)
  Api/FinTrack.Api                        Azure Functions app; folders per context
  Web/FinTrack.Web                        Blazor WASM
tests/
  Common/                                 test helpers linked into test projects (not a project)
  FinTrack.Shared.Tests                   kernel unit and property tests, architecture guard tests
  FinTrack.Shared.Infrastructure.IntegrationTests   MongoDB adapter against a real MongoDB
  FinTrack.Budget.Domain.Tests
  FinTrack.Budget.Application.Tests
  FinTrack.Budget.Infrastructure.IntegrationTests   Budget storage format and handlers against a real MongoDB (created in phase 1a, step 3)
  FinTrack.Api.IntegrationTests
  FinTrack.Web.Tests                      plain unit tests of the Web app's non-UI code (Api client, formatting and input, form and view models, error texts); no UI test library
scripts/                                  PowerShell 7 scripts (prerequisite check, local run); scripts/dev: screenshot helper (Node)
docs/ARCHITECTURE.md                      specification (source of truth)
docs/DESIGN.md                            UI rules, colours, typography
docs/LOCAL-SETUP.md                       prerequisites and running locally
docs/GETTING-STARTED.md                   how to start using the app; where data lives; backups (script, schedule, restore)
docs/plans/                               step-by-step plans per stage
infra/                                    Bicep (cloud phase)
```

`FinTrack` is an internal working name and namespace prefix, not a product name.

`FinTrack.Shared.Kernel` has one package, FluentResults: no MongoDB, no mediator library. Anything that needs either goes to `FinTrack.Shared.Infrastructure`, which Domain and Application projects never reference. Do not create a project before the phase that needs it.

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
14. **The repository is public.** Never commit financial data, database dumps, secrets, API keys or connection strings. Use user secrets and environment variables. Keep `local.settings.json` out of git; maintain `local.settings.example.json`. Tests, fixtures, seed data, screenshots and docs use invented numbers only.

## Planned later: AI agents (do not build yet)

Phase 7 adds an `Insights` context with AI agents (portfolio explanations, questions, market and asset research). See `docs/ARCHITECTURE.md` section 12. Until then:

- Do not add any LLM SDK, agent framework or AI code.
- Do keep every context's read-only summary queries in its `Contracts` project with stable, documented DTOs. They are the future agent tools.
- Agents will be read-only: they never write to the journal and can only create drafts with `Source = Agent:<name>` for the user to confirm. Do not design anything that would need an agent to write directly.

## Domain invariants

The list in `docs/ARCHITECTURE.md` section 7 is binding. The most important:

- `Available` of a savings bucket is never negative.
- `Available = NetContributed − OutstandingPrincipal`.
- A repayment never exceeds outstanding principal. Repayments are not income.
- Plan shortfalls are computed and are not loans.
- Allocation splits sum exactly to the payment.
- State always comes from the journal.

Any new domain behaviour needs tests for the invariants it touches. A new Budget command also joins the model test (`tests/FinTrack.Budget.Application.Tests/Histories/BudgetModelTests.cs`), so it runs in random histories with every other command.

## How to work

- Work in small vertical slices: domain + handler + function + test, one use case at a time.
- **Domain first, tests first.** Write the domain test, then the domain code, then the handler, then the function, then UI.
- Follow the phases in `docs/ARCHITECTURE.md` section 8. Do not implement items tagged `[P2]`, `[Later]` or listed as out of scope unless asked. Do leave the extension points the spec describes.
- Do not add libraries, projects or patterns beyond this file without asking.
- **Licences**: the project is AGPL-3.0; dependencies must use permissive open-source licences (MIT, Apache-2.0, BSD). Before proposing any package, check its current licence and say what it is. Never add a package that needs a paid or copyleft licence for commercial use. One accepted exception, for fonts only: Inter, self-hosted under OFL-1.1.
- **Git workflow**: `main` is protected. Each plan step is one branch (`stage-<phase>/NN-short-name`, for example `stage-1a/12-read-contracts`) and one pull request, merged by the developer only when CI is green. Never commit to `main` directly.
- The step-by-step plan for the current stage is in `docs/plans/`. Tick a step when its pull request is merged.
- UI work follows `docs/DESIGN.md`: use its theme tokens, never hard-coded colours in components.
- **Deferred is not dropped.** Everything in the spec stays planned; simplifications in early phases are steps, so keep the extension points and do not design them away.
- Prefer clarity over cleverness: this is financial code and must be easy to audit.
- Before saying a task is done: build, run the tests, and state what was verified and what was not.

**Current phase: 2 (Budget extensions).** Plan: `docs/plans/stage-2-plan.md` (approved 6 Dec 2026; decisions C1 to C20; steps on branches `stage-2/NN-short-name`), in two stages: 2a (backups, accounts and reconciliation, month-end history, historical FX rates, the monthly report, bulk pause, proportional repayment; steps 1 to 14) and 2b (report charts, goals, `Priority` and automatic allocation, database-side journal paging; steps 15 to 25). Period snapshots and stored projections only when measured replay requires them (C9). Stage 0 (Foundation), phase 1a (first usable version) and phase 1b (Budget core) are complete; `docs/plans/stage-0-plan.md`, `docs/plans/stage-1a-plan.md` and `docs/plans/stage-1b-plan.md` record what exists and why, step by step (1a: decisions D1 to D17; 1b: B1 to B23; every later decision in `docs/ARCHITECTURE.md`'s decision log). How to use the app: `docs/GETTING-STARTED.md`.

## Commands

Fill in exact scripts as they are created; keep this section current.

```
pwsh scripts/check-prereqs.ps1  # local prerequisites and MongoDB replica-set state (docs/LOCAL-SETUP.md)
pwsh scripts/run-local.ps1      # Azurite + Api (func, :7071) + Web (:5180); builds Api then Web, then starts both with --no-build (no CS2012 race); creates local.settings.json if missing; Ctrl+C stops all
pwsh scripts/backup-local.ps1 -Destination <folder> [-Database fintrack] [-Keep 10]
                                # mongodump into <folder>\yyyy-MM-dd_HHmm (needs MongoDB Database Tools; folder outside the repo,
                                # or FINTRACK_BACKUP_DIR); repeats while a ledger head changes; keeps the newest N of its own folders
pwsh scripts/backup-local.ps1 -Restore <backup folder> [-TargetDatabase <name>]
                                # default: into a new <db>_restored_<time>; an existing target only after typing its name, Api stopped
dotnet build
dotnet test                     # Microsoft.Testing.Platform runner (set in global.json)
dotnet test --project <path>    # one test project; MTP mode needs --project, not a bare path
                                # integration tests need MongoDB: FINTRACK_TEST_MONGO, default mongodb://localhost:27017/?replicaSet=rs0
dotnet run                      # from src/Api/FinTrack.Api: builds and starts the Functions host on :7071 (Core Tools' recommended way for .NET isolated); needs local.settings.json (copy local.settings.example.json) and Azurite
dotnet run                      # from src/Web/FinTrack.Web; http://localhost:5180 (the Api allows this origin)
node scripts/dev/screenshot.mjs --url <url> --out <png> [--width 360] [--theme dark] [--wait <text>] [--click "a >> b"]
                                # headless Edge/Chrome screenshot for UI checks (options at the top of the script)
dotnet tool restore             # once: installs the local tools of dotnet-tools.json (Stryker.NET)
dotnet stryker --config-file ../../stryker-config.json --project FinTrack.Budget.Domain.csproj
                                # mutation testing, run from tests/FinTrack.Budget.Domain.Tests (Application, Kernel and the
                                # Infrastructure projects likewise, the latter with MongoDB: commands in docs/plans/test-audit.md);
                                # report in StrykerOutput/ (ignored). Not for the Web project (Blazor). Afterwards
                                # `dotnet build --no-incremental`: Stryker leaves its mutated build in bin/
dotnet test --project tests/FinTrack.Budget.Infrastructure.IntegrationTests -c Release --no-build --filter-class "*ReplaySpeedTests*" --explicit only --output Detailed
                                # replay timing on a generated journal (explicit; MongoDB; Release build first);
                                # figures recorded in docs/plans/test-audit.md, "Replay speed"
```

Local prerequisites: .NET SDK, Azure Functions Core Tools, MongoDB Community 8.0 or later running as a single-node replica set, Node.js and Azurite. Setup: `docs/LOCAL-SETUP.md`. Docker is optional, never required (`docker-compose.yml`).

## Quick reference

Only what the sections above and below do not say; they stay the rules.

- **Versions** (central in `Directory.Packages.props`, each with its licence comment; projects reference packages without a version): .NET SDK 10.0.404 (`global.json`, roll forward within the feature band), Functions Worker 2.52 / Worker.Sdk 2.1, MongoDB.Driver 3.14, Mediator 3.0.2, FluentResults 4.0, FluentValidation 12.2, MudBlazor 9.13, Microsoft.Extensions 10.0.x, xunit.v3 4.0.3 on Microsoft.Testing.Platform, Shouldly 4.3, CsCheck 5.0.1; Stryker.NET as a local tool (`dotnet-tools.json`).
- **As CI runs it** (`.github/workflows/ci.yml`, MongoDB 8.0 single-node replica set): `dotnet build FinTrack.sln --configuration Release`, then `dotnet test --solution FinTrack.sln --configuration Release --no-build`. A step builds Debug and Release with 0 warnings before it is reported done.
- **End-to-end runs** use a throwaway database and never `fintrack`: `Mongo__DatabaseName=fintrack_e2e_<step>`; offline rates where they do not matter with `FxRates__BaseAddress=http://127.0.0.1:9/` and `FxRates__Timeout=00:00:02`. Drop the database afterwards and check that ports 7071, 5180 and 10000 are free after Ctrl+C.
- **Tests:**
  - Names are prose (`AnOverlappingPause_IsRefused_AndAnAdjacentOneIsNot`), one behaviour each, assertions with Shouldly; invented amounts only.
  - Shared helpers: `tests/Common` (`FakeClock`, `ResultAssertions`, `AssemblyGraph`, linked into every test project by `tests/Directory.Build.props`); `FinTrack.Budget.Application.Tests/Fakes.cs` (`FakeLedger`, `CallLog`); `Histories/InMemoryBudget.cs` for the model test.
  - MongoDB fixtures create a unique database per test class: `MongoDatabaseFixture` (Shared.Infrastructure), `BudgetFixture` (Budget.Infrastructure), `ApiFixture` (Api, built from `ApiComposition`).
  - CsCheck properties run longer with the environment variable `CsCheck_Time=20` (seconds); run the model test that way once per step that changes Budget.
  - The guard tests must stay green: architecture and project references (`FinTrack.Shared.Tests/Architecture`), stable entry type names, contract enum copies, every validator registered, every error code with a text.
  - The live Frankfurter test (`AgainstTheRealService`) and the two replay timing tests (`ReplaySpeedTests`, plan 1b step 19) are explicit, so they show as skipped. Stryker's runner runs explicit tests, so the Budget.Infrastructure run filters the timing tests out (`docs/plans/test-audit.md`).
- **Done means** (stage plans, "Rules for every step"): tests first; 3 to 5 hand mutations of the new code, each compiling and each caught (Stryker for whole projects only in its own step); the end-to-end run above; UI checked at 360 and 1280 px in light and dark; edited files with LF and no invisible characters; the step ticked with a "Result" note (what was verified and what was not); ARCHITECTURE (with its decision log), this file and DESIGN updated when a decision changed.
- **Pitfalls:** `dotnet test` needs `--project` for one project (MTP mode); after Stryker run `dotnet build --no-incremental`; a validator not registered in `AddBudget` silently does not run (step 1b-10); a `string` component parameter needs `@` before an expression; renaming a C# property never changes storage or JSON names, but a missing mapping case throws at run time, so the Api tests are the safety net.

## Conventions

- One command or query per file, with its handler and validator next to it.
- Naming: commands are imperative (`AddDeposit`), queries start with `Get`, events are past tense (`DepositAdded`).
- Function names match the use case; routes are REST-like and versioned (`/api/v1/...`).
- Entry types, enum values and collection names follow the spec exactly.
- Store documents only through `AppendOnlyCollection<T>` (journal, outbox, processed events) or `MutableCollection<T>` (aggregates, settings), and reference data only through `ReferenceCollection<T>` (`ref_` collections, from phase 1a), all from `FinTrack.Shared.Infrastructure/Mongo`; never use a raw `IMongoCollection` in a context (the outbox sweep is the one exception). Each context creates its indexes in an `IMongoIndexInitializer` and maps its document types to collections with `AddLedgerDocuments`; commands write only through `ILedger`. Domain types are mapped in the context's `<Context>MongoMapping` by hand: explicit element names, every element required except fields optional by design (`MapOptional`: not written when empty, read as empty when missing), the private constructor mapped by reflection; a raw-BSON test pins each stored shape.
- Input validation lives in a FluentValidation validator next to the command, registered by hand in `AddBudget` (a guard test in the Api tests requires every validator of `Budget.Application`); the pipeline turns failures into `validation.failed` errors (`field`, `rule`), and ledger commands (`ILedgerCommand`) are retried on `concurrency.conflict`, so handlers contain neither.
- Integration event handlers are registered with `AddIntegrationEventHandler<TEvent, THandler>()` and must commit with `LedgerCommit.HandledEvent` set (stable handler name), so a repeated delivery writes nothing.
- Mongo collections are prefixed by context (`budget_journal`, `budget_buckets`, `inv_journal`). Each context also has `<ctx>_ledger_heads`, `<ctx>_outbox` and `<ctx>_processed_events`. Reference data shared by all owners (FX rates, later prices) lives in `ref_` collections and is reached only through `ReferenceCollection<T>`; its types implement `IReferenceDocument` (explicit mapping in `RegisterMapping`, never an owner document). FX rates come only from `IFxRateProvider` (kernel), registered with `AddFxRates()`; its options are in the `FxRates` section and default to Frankfurter with a 5 s limit.
- Stored events carry a stable event name declared on the type, never the CLR type name. The same holds for subtypes stored in one collection (journal entry types): each has an explicit stable `type` name in the Infrastructure mapping, and a guard test requires one.
- Commands carry the client-generated ID of what they create; a repeat with the same ID and the same content succeeds and writes nothing, a repeat with different content fails with `<object>.id_reused` (invariant 13). A command that writes several entries carries one client ID per entry and a client-generated `GroupId` set on each (`EntryInfo.GroupId`, `JournalWriter.WriteAsync(entryIds, groupId, …)`); a repeat must match the whole group exactly, and a stored group ID is never reused.
- Accounts (phase 2, C2 to C4): an `Account` is a mutable document (`budget_accounts`) like a bucket; an actual balance is a `BalanceObserved` journal entry (zero or above, moves no money), and an account's balance on a day is its latest observation on or before it. Entries never name an account; reconciliation compares per currency the `Available` of active savings buckets with the accounts' balances, and a difference is resolved by a confirmed `AddAdjustment`, never written automatically. As of a past day it is "as known today" (`BudgetSnapshot.StateOn`: entries dated up to the day plus every reversal), and archived buckets and accounts count when they held money that day (step 4).
- Reports (phase 2, C6, C7): month-end figures come from one replay that keeps each month's last state (`BudgetState`, the one state builder), never from stored snapshots; past plan accruals from `PlanSchedule` with today's definitions. Reports are as known today. Their queries and DTOs live in `Budget.Contracts` `V1.Reports`, every field documented. A past rate comes from `IFxRateProvider`'s historical lookup and is never invented: a missing one is a gap with `fx.rate_unavailable`.
- Plans, pauses, limits and repayment plans are journal entries that move no money (ARCHITECTURE 4.2), never stored documents or bucket fields; a plan, pause or loan is identified by the ID of the entry that created it and derived by replay. Every change to one of them, and every reversal of one, must leave each month before the current one unchanged (invariant 6, `plan.past_period_changed`). Their entry types implement `IDefinitionEntry`, so `JournalWriter` holds them and their reversals to invariant 6 by one generic comparison (`BudgetState.FirstPastPeriodChange`); what a month accrues is decided in one place, `PlanSchedule.Accrual`, where pauses and the limit cap join.
- Read contracts (`V1`) grow additively only: new properties, enum members, request properties with a default, queries; a rename, removal or change of meaning is a `V2` (ARCHITECTURE 2.6). New properties go last: with a default where one is meaningful, otherwise as a `required` init property in the record body (step 13), never inserted before an existing one.
- JSON over HTTP: camelCase, enums as names, dates `yyyy-MM-dd`, months `yyyy-MM` (`YearMonth`), instants ISO 8601 UTC ending in `Z`, **amounts (every `decimal`) as strings** with their exact scale next to their currency code (a `Money` amount always has its currency's decimal places: `"0.00"`, `"50.00"`); one set of serializer options in the kernel (`FinTrackJson.Options`) serves the Api and the Web app, and reading is strict (ARCHITECTURE 2.7). Functions read bodies with `RequestBody.ReadAsync<T>` (an unreadable body is `validation.failed`, rule `JsonFormat`); the Web app calls the Api only through `ApiClient`.
- API errors: RFC 7807 `ProblemDetails` built from `Result` by `ProblemDetailsMapper`, with a stable error code (`bucket.insufficient_funds`) and parameters. The UI maps codes to text.
- New functions go into `src/Api/FinTrack.Api/<Context>/`; services are registered in `ApiComposition`, which the Api integration tests also use. A context registers itself with one call from its Infrastructure project (`AddBudget()`), which also registers its Application services (validators, state loader).
- Read Budget state only through `BudgetStateLoader` (ledger version first, then settings, buckets, journal); balances only from `BudgetSnapshot.StateAsOf(today)` (`BudgetState.Replay(buckets, journal, today)`, the one state builder; today from the clock and the owner's settings). A new journal entry type needs a stable name in `BudgetMongoMapping.JournalEntryTypes` (guard test), a case in `BudgetState.Apply`, and a raw-BSON test of its shape. Every entry command writes through `JournalWriter` (client IDs, consistent state, targets with `Unallocated` on demand, repeat first over the whole group, rules, invariant 1 by one replay with every new entry, one commit); single-bucket commands through its thin `BucketEntryWriter`. Reversals are resolved inside `BudgetState.Replay` (reversed entries and reversals are left out); `Apply` is for effective entries. Every new entry type also gets a case in `JournalEntryDependencies` (whether effective entries refer to it: `entry.has_dependents`, B5), in `ReverseEntry`'s list of the buckets it touches (`bucket.archived`), and in the journal's mapping and bucket filter (`JournalContractMapping`, `GetJournalHandler`); an unknown type throws in each. The writer's replay checks invariant 4 (`loan.repayment_exceeds_outstanding`) before invariant 1, both with the first day they break.
- `Contracts` never references `Domain`: it has its own copies of enums (same member names, guarded by a test), mapped explicitly in `Application`; IDs travel as `Guid`. Functions read route and query values with `RequestValues` (no route constraints).
- UI text: English only for now, but every user-facing string comes from resource files (`IStringLocalizer`); no hard-coded or concatenated strings. Format numbers, dates and money by the user's locale setting: it is the app's `CurrentCulture` (applied in `Program.cs` before the first render), so format with the current culture. Show instants in the owner's time zone (`OwnerDate.LocalTime`), and take "today" from `OwnerDate.Today`.
- Money in the Web app: show it only through `MoneyFormatter` or the `Amount` component (ISO code, currency precision, real minus sign), and read typed amounts only through `MoneyInput.Parse` (strict, never rounds). Show errors with `ErrorAlert` / `SharedResource.ErrorText(localizer, ErrorInfo, culture)`; a code with parameters may add an `Error.<code>.WithParams` template next to its plain text. Shared pieces (`Amount`, `ErrorAlert`, `EmptyState`, `CardSkeletons`, `TableSkeleton`) live in `src/Web/FinTrack.Web/Shared`.
- Web app structure: one folder per area (`Accounts`, `Allocations`, `Buckets`, `Entries`, `Journal`, `Loans`, `Overview`, `Plans`, `Reconcile`, `Settings`) holding its Api client over `ApiClient` and its plain view and form models, tested in `FinTrack.Web.Tests`; routable pages in `Pages/`. Razor files stay thin: binding, layout and calls into those classes. Navigation from phase 2 (C10): the drawer lists every page; the bottom navigation has five items (Overview, Plans, Journal, Reports, More), More holding Buckets, Loans and Settings; Accounts are a tab of Buckets. Charts are MudBlazor's (no chart library, C8), each with a table and CSV export (C18, built from the DTO's figures); bucket colours follow creation order of the active user buckets (C11). A form checks the server's rules before sending, with the server's error codes where they exist (`input.*` codes otherwise), and generates one client ID per form so a double submit writes once. A component parameter of type `string` takes an attribute without `@` as literal text, so an expression there needs `@` (found in step 16).
- Logging: structured, through `ILogger`; never log amounts, balances, keys or personal data.
- Small commits with conventional messages (`feat:`, `fix:`, `test:`, `docs:`, `refactor:`).

## Agents

Project agents in `.claude/agents/` add FinTrack knowledge to the global ones in `~/.claude/agents/`; one with the same name replaces the global agent in this repository.

| Agent | Model | Kind | Use for |
|---|---|---|---|
| `budget-ledger` | opus | project specialist | Budget back-end slices that add or change an entry type, command, rule, invariant, or plan, pause, limit, loan, repayment-plan or allocation calculation (`JournalWriter`, `BudgetState`, `PlanSchedule`), end to end with storage, function and tests |
| `frontend-implementer` | sonnet | overrides global | everything in `src/Web/FinTrack.Web`, by `docs/DESIGN.md` and the Web conventions above |
| `code-reviewer` | opus | overrides global | every step and every change before a commit; FinTrack checklist (invariants, write-path touch points, storage and JSON formats, boundaries, Web rules); read-only |
| `planner` | opus | overrides global | stage plans in `docs/plans/stage-<phase>-plan.md`, in the format of `stage-1b-plan.md`, with an agent per step |

The global `implementer`, `senior-implementer`, `scaffolder`, `test-writer` and `debugger` are used as they are; this file gives them the project knowledge.

How the planner assigns steps (the cheapest agent that can do the step well):

- Budget write path or replayed state (new entry types, commands, rules, invariants, calculations) → `budget-ledger`.
- Read-only queries and DTOs over state that already exists, and their functions → `implementer`.
- Shared kernel, `FinTrack.Shared.Infrastructure` (`ILedger`, serialization, outbox, FX), anything across contexts, a new context's skeleton, auth, stored-format changes that need an upcaster → `senior-implementer`.
- Web → `frontend-implementer`.
- Mechanical copies of an existing example (DTOs, registration lines, renames) → `scaffolder`.
- Mutation-testing and test-audit steps, tests added after the fact → `test-writer`.
- Bugs and failing builds or tests → `debugger`; it stops and reports when the fix touches an invariant or the write path, and the fix goes to `budget-ledger`.
- Docs-only steps (R) → the orchestrator. Every step → `code-reviewer` afterwards.

Planned later, not yet created: an Investments specialist with the phase 3 plan; nothing for cloud, auth or deployment before phase 6.
