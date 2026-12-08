# Conventions

The rules `CLAUDE.md` points to, by area. Both files are binding; `CLAUDE.md` holds the architecture rules, the invariants and how to work.

## Back end

- One command or query per file, with its handler and validator next to it.
- Naming: commands are imperative (`AddDeposit`), queries start with `Get`, events are past tense (`DepositAdded`).
- Function names match the use case; routes are REST-like and versioned (`/api/v1/...`).
- Entry types, enum values and collection names follow the spec exactly.
- Store documents only through `AppendOnlyCollection<T>` (journal, outbox, processed events) or `MutableCollection<T>` (aggregates, settings), and reference data only through `ReferenceCollection<T>` (`ref_` collections, from phase 1a), all from `FinTrack.Shared.Infrastructure/Mongo`; never use a raw `IMongoCollection` in a context (the outbox sweep is the one exception). Each context creates its indexes in an `IMongoIndexInitializer` and maps its document types to collections with `AddLedgerDocuments`; commands write only through `ILedger`. Domain types are mapped in the context's `<Context>MongoMapping` by hand: explicit element names, every element required except fields optional by design (`MapOptional`: not written when empty, read as empty when missing), the private constructor mapped by reflection; a raw-BSON test pins each stored shape.
- Input validation lives in a FluentValidation validator next to the command, registered by hand in `AddBudget` (a guard test in the Api tests requires every validator of `Budget.Application`); the pipeline turns failures into `validation.failed` errors (`field`, `rule`), and ledger commands (`ILedgerCommand`) are retried on `concurrency.conflict`, so handlers contain neither.
- Integration event handlers are registered with `AddIntegrationEventHandler<TEvent, THandler>()` and must commit with `LedgerCommit.HandledEvent` set (stable handler name), so a repeated delivery writes nothing.
- Mongo collections are prefixed by context (`budget_journal`, `budget_buckets`, `inv_journal`). Each context also has `<ctx>_ledger_heads`, `<ctx>_outbox` and `<ctx>_processed_events`. Reference data shared by all owners (FX rates, later prices) lives in `ref_` collections and is reached only through `ReferenceCollection<T>`; its types implement `IReferenceDocument` (explicit mapping in `RegisterMapping`, never an owner document). FX rates come only from `IFxRateProvider` (kernel), registered with `AddFxRates()`; its options are in the `FxRates` section and default to Frankfurter with a 5 s limit. Current totals use `GetRateAsync` (with its newest-stored fallback); a past date uses `GetRatesOnAsync` (one call for all the dates a request needs: it makes at most one time-series request), whose answer per date is the rates with their rate date or a gap with `fx.rate_unavailable`; a caller never fills a gap with another rate.
- Stored events carry a stable event name declared on the type, never the CLR type name. The same holds for subtypes stored in one collection (journal entry types): each has an explicit stable `type` name in the Infrastructure mapping, and a guard test requires one.
- Commands carry the client-generated ID of what they create; a repeat with the same ID and the same content succeeds and writes nothing, a repeat with different content fails with `<object>.id_reused` (invariant 13). A command that writes several entries carries one client ID per entry and a client-generated `GroupId` set on each (`EntryInfo.GroupId`, `JournalWriter.WriteAsync(entryIds, groupId, …)`); a repeat must match the whole group exactly, and a stored group ID is never reused.
- Accounts (phase 2, C2 to C4): an `Account` is a mutable document (`budget_accounts`) like a bucket; an actual balance is a `BalanceObserved` journal entry (zero or above, moves no money), and an account's balance on a day is its latest observation on or before it. Entries never name an account; reconciliation compares per currency the `Available` of active savings buckets with the accounts' balances, and a difference is resolved by a confirmed `AddAdjustment`, never written automatically. As of a past day it is "as known today" (`BudgetSnapshot.StateOn`: entries dated up to the day plus every reversal), and archived buckets and accounts count when they held money that day (step 4).
- Reports (phase 2, C6, C7): month-end figures come from one replay that keeps each month's last state (`BudgetState`, the one state builder), never from stored snapshots; past plan accruals from `PlanSchedule` with today's definitions. Reports are as known today. Their queries and DTOs live in `Budget.Contracts` `V1.Reports`, every field documented. A past rate comes from `IFxRateProvider`'s historical lookup and is never invented: a missing one is a gap with `fx.rate_unavailable`. A report's point for the current month is today, also asked through the historical lookup (never `GetRateAsync`'s fallback). Net worth per currency is the sum of `Available` over every bucket of it (investment and archived ones included), as on the overview (step 8).
- Plans, pauses, limits and repayment plans are journal entries that move no money (ARCHITECTURE 4.2), never stored documents or bucket fields; a plan, pause or loan is identified by the ID of the entry that created it and derived by replay. Every change to one of them, and every reversal of one, must leave each month before the current one unchanged (invariant 6, `plan.past_period_changed`). Their entry types implement `IDefinitionEntry`, so `JournalWriter` holds them and their reversals to invariant 6 by one generic comparison (`BudgetState.FirstPastPeriodChange`); what a month accrues is decided in one place, `PlanSchedule.Accrual`, where pauses and the limit cap join.
- Read contracts (`V1`) grow additively only: new properties, enum members, request properties with a default, queries; a rename, removal or change of meaning is a `V2` (ARCHITECTURE 2.6). New properties go last: with a default where one is meaningful, otherwise as a `required` init property in the record body (step 13), never inserted before an existing one.
- JSON over HTTP: camelCase, enums as names, dates `yyyy-MM-dd`, months `yyyy-MM` (`YearMonth`), instants ISO 8601 UTC ending in `Z`, **amounts (every `decimal`) as strings** with their exact scale next to their currency code (a `Money` amount always has its currency's decimal places: `"0.00"`, `"50.00"`); one set of serializer options in the kernel (`FinTrackJson.Options`) serves the Api and the Web app, and reading is strict (ARCHITECTURE 2.7). Functions read bodies with `RequestBody.ReadAsync<T>` (an unreadable body is `validation.failed`, rule `JsonFormat`); the Web app calls the Api only through `ApiClient`.
- API errors: RFC 7807 `ProblemDetails` built from `Result` by `ProblemDetailsMapper`, with a stable error code (`bucket.insufficient_funds`) and parameters. The UI maps codes to text.
- New functions go into `src/Api/FinTrack.Api/<Context>/`; services are registered in `ApiComposition`, which the Api integration tests also use. A context registers itself with one call from its Infrastructure project (`AddBudget()`), which also registers its Application services (validators, state loader).
- Read Budget state only through `BudgetStateLoader` (ledger version first, then settings, buckets, journal); balances only from `BudgetSnapshot.StateAsOf(today)` (`BudgetState.Replay(buckets, journal, today)`, the one state builder; today from the clock and the owner's settings). A new journal entry type needs a stable name in `BudgetMongoMapping.JournalEntryTypes` (guard test), a case in `BudgetState.Apply`, and a raw-BSON test of its shape. Every entry command writes through `JournalWriter` (client IDs, consistent state, targets with `Unallocated` on demand, repeat first over the whole group, rules, invariant 1 by one replay with every new entry, one commit); single-bucket commands through its thin `BucketEntryWriter`. Reversals are resolved inside `BudgetState.Replay` (reversed entries and reversals are left out); `Apply` is for effective entries. Every new entry type also gets a case in `JournalEntryDependencies` (whether effective entries refer to it: `entry.has_dependents`, B5), in `ReverseEntry`'s list of the buckets it touches (`bucket.archived`), and in the journal's mapping and bucket filter (`JournalContractMapping`, `GetJournalHandler`); an unknown type throws in each. The writer's replay checks invariant 4 (`loan.repayment_exceeds_outstanding`) before invariant 1, both with the first day they break.
- `Contracts` never references `Domain`: it has its own copies of enums (same member names, guarded by a test), mapped explicitly in `Application`; IDs travel as `Guid`. Functions read route and query values with `RequestValues` (no route constraints).
- Logging: structured, through `ILogger`; never log amounts, balances, keys or personal data.

## Web

- UI text: English only for now, but every user-facing string comes from resource files (`IStringLocalizer`); no hard-coded or concatenated strings. Format numbers, dates and money by the user's locale setting: it is the app's `CurrentCulture` (applied in `Program.cs` before the first render), so format with the current culture. Show instants in the owner's time zone (`OwnerDate.LocalTime`), and take "today" from `OwnerDate.Today`.
- Money in the Web app: show it only through `MoneyFormatter` or the `Amount` component (ISO code, currency precision, real minus sign), and read typed amounts only through `MoneyInput.Parse` (strict, never rounds). Show errors with `ErrorAlert` / `SharedResource.ErrorText(localizer, ErrorInfo, culture)`; a code with parameters may add an `Error.<code>.WithParams` template next to its plain text. Shared pieces (`Amount`, `ErrorAlert`, `EmptyState`, `CardSkeletons`, `TableSkeleton`) live in `src/Web/FinTrack.Web/Shared`.
- Web app structure: one folder per area (`Accounts`, `Allocations`, `Buckets`, `Entries`, `Journal`, `Loans`, `Overview`, `Plans`, `Reconcile`, `Reports`, `Settings`) holding its Api client over `ApiClient` and its plain view and form models, tested in `FinTrack.Web.Tests`; routable pages in `Pages/`. Razor files stay thin: binding, layout and calls into those classes. Navigation from phase 2 (C10): the drawer lists every page; the bottom navigation has five items (Overview, Plans, Journal, Reports, More), More holding Buckets, Loans and Settings; Accounts are a tab of Buckets. A new page is a navigation item (`Layout/NavigationItems`) or is added to the `LinkedPages` list of `NavigationItemsTests` with the page that links to it, so every page stays reachable on phones (plan 2 step 9). Charts are MudBlazor's (no chart library, C8), each with a table and CSV export (C18, built from the DTO's figures); bucket colours follow creation order of the active user buckets (C11). A form checks the server's rules before sending, with the server's error codes where they exist (`input.*` codes otherwise), and generates one client ID per form so a double submit writes once. A component parameter of type `string` takes an attribute without `@` as literal text, so an expression there needs `@` (found in step 16).

## Tests and verification

- **Versions**: `Directory.Packages.props` is the only list (central versions, each with its licence comment; projects reference packages without a version). The SDK is in `global.json` (roll forward within the feature band), the local tools (Stryker.NET, nuget-license) in `dotnet-tools.json`. The Microsoft packages stay on the .NET 10 line; tests run on xunit.v3 with Microsoft.Testing.Platform. Dependabot (`.github/dependabot.yml`) proposes patch and minor updates weekly; merge one only with CI green (its `Licences` job checks every package, transitive included, against `.github/allowed-licences.json`), and after the UI check for a MudBlazor update. A new package or a major version is a decision of its own (ARCHITECTURE decision log).
- **End-to-end runs** use a throwaway database and never `fintrack`: `Mongo__DatabaseName=fintrack_e2e_<step>`; offline rates where they do not matter with `FxRates__BaseAddress=http://127.0.0.1:9/` and `FxRates__Timeout=00:00:02`. Drop the database afterwards and check that ports 7071, 5180 and 10000 are free after Ctrl+C.
- **Tests:**
  - Names are prose (`AnOverlappingPause_IsRefused_AndAnAdjacentOneIsNot`), one behaviour each, assertions with Shouldly; invented amounts only (public reference data, such as a recorded Frankfurter answer, may be used as published: CLAUDE.md rule 14).
  - Shared helpers: `tests/Common` (`FakeClock`, `ResultAssertions`, `AssemblyGraph`, linked into every test project by `tests/Directory.Build.props`); `FinTrack.Budget.Application.Tests/Fakes.cs` (`FakeLedger`, `CallLog`); `Histories/InMemoryBudget.cs` for the model test.
  - MongoDB fixtures create a unique database per test class: `MongoDatabaseFixture` (Shared.Infrastructure), `BudgetFixture` (Budget.Infrastructure), `ApiFixture` (Api, built from `ApiComposition`).
  - CsCheck properties run longer with the environment variable `CsCheck_Time=20` (seconds); run the model test that way once per step that changes Budget.
  - The guard tests must stay green: architecture and project references (`FinTrack.Shared.Tests/Architecture`), stable entry type names, contract enum copies, every validator registered, every error code with a text.
  - The live Frankfurter test (`AgainstTheRealService`) and the two replay timing tests (`ReplaySpeedTests`, plan 1b step 19) are explicit, so they show as skipped. Stryker's runner runs explicit tests, so the Budget.Infrastructure run filters the timing tests out (`docs/plans/test-audit.md`).
- **Done means** (stage plans, "Rules for every step"): tests first; 3 to 5 hand mutations of the new code, each compiling and each caught (Stryker for whole projects only in its own step); the end-to-end run above; UI checked at 360 and 1280 px in light and dark; edited files with LF and no invisible characters; the step ticked with a "Result" note (what was verified and what was not); ARCHITECTURE (with its decision log), `CLAUDE.md`, this file and DESIGN updated when a decision changed.
- **Pitfalls:** `dotnet test` needs `--project` for one project (MTP mode); after Stryker run `dotnet build --no-incremental`; a validator not registered in `AddBudget` silently does not run (step 1b-10); a `string` component parameter needs `@` before an expression; renaming a C# property never changes storage or JSON names, but a missing mapping case throws at run time, so the Api tests are the safety net.

Commands beyond the daily ones in `CLAUDE.md`:

```
pwsh scripts/backup-local.ps1 -Destination <folder> [-Database fintrack] [-Keep 10]
                                # mongodump into <folder>\yyyy-MM-dd_HHmm (needs MongoDB Database Tools; folder outside the repo,
                                # or FINTRACK_BACKUP_DIR); repeats while a ledger head changes; keeps the newest N of its own folders
pwsh scripts/backup-local.ps1 -Restore <backup folder> [-TargetDatabase <name>]
                                # default: into a new <db>_restored_<time>; an existing target only after typing its name, Api stopped
dotnet run                      # from src/Api/FinTrack.Api: builds and starts the Functions host on :7071 (Core Tools' recommended way for .NET isolated); needs local.settings.json (copy local.settings.example.json) and Azurite
dotnet run                      # from src/Web/FinTrack.Web; http://localhost:5180 (the Api allows this origin)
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
