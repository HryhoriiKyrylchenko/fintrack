---
paths:
  - "src/Shared/**"
  - "src/Budget/**"
  - "src/Accounts/**"
  - "src/Tools/**"
  - "src/Api/**"
---

# Back-end conventions

Binding with `CLAUDE.md` for everything in `src/` outside the Web app (Budget, Accounts, kernel, storage, JSON, errors, functions, reports, tools). The steps of a new Budget or Accounts command or entry type, with every touch point, are in `.claude/agents/ledger.md` ("How a slice is built").

## Commands, queries, functions

- One command or query per file, with its handler and validator next to it.
- Naming: commands are imperative (`AddDeposit`), queries start with `Get`, events are past tense (`DepositAdded`).
- Function names match the use case; routes are REST-like and versioned (`/api/v1/...`).
- Entry types, enum values and collection names follow the spec exactly.
- Input validation lives in a FluentValidation validator next to the command, registered by hand in `AddBudget` or `AddAccounts` (a guard test in the Api tests requires every validator of `Budget.Application` and `Accounts.Application`); the pipeline turns failures into `validation.failed` errors (`field`, `rule`), and ledger commands (`ILedgerCommand`) are retried on `concurrency.conflict`, so handlers contain neither.
- Commands carry the client-generated ID of what they create; a repeat with the same ID and the same content succeeds and writes nothing, a repeat with different content fails with `<object>.id_reused` (invariant 13). A command that writes several entries carries one client ID per entry and a client-generated `GroupId` set on each (`EntryInfo.GroupId`, `JournalWriter.WriteAsync(entryIds, groupId, …)`); a repeat must match the whole group exactly, and a stored group ID is never reused.
- New functions go into `src/Api/FinTrack.Api/<Context>/`; services are registered in `ApiComposition`, which the Api integration tests also use. A context registers itself with one call from its Infrastructure project (`AddBudget()`), which also registers its Application services (validators, state loader).
- Functions read route and query values with `RequestValues` (no route constraints).
- Logging: structured, through `ILogger`; never log amounts, balances, keys or personal data.

## Storage

- Store documents only through `AppendOnlyCollection<T>` (journal, outbox, processed events) or `MutableCollection<T>` (aggregates, settings), and reference data only through `ReferenceCollection<T>` (`ref_` collections, from phase 1a), all from `FinTrack.Shared.Infrastructure/Mongo`; never use a raw `IMongoCollection` in a context (the outbox sweep is the one exception; a `Tool` project (plan 2 C23) is outside the contexts and may use the driver directly).
- Each context creates its indexes in an `IMongoIndexInitializer` and maps its document types to collections with `AddLedgerDocuments`; commands write only through `ILedger`.
- Domain types are mapped in the context's `<Context>MongoMapping` by hand: explicit element names, every element required except fields optional by design (`MapOptional`: not written when empty, read as empty when missing), the private constructor mapped by reflection; a raw-BSON test pins each stored shape.
- Integration event handlers are registered with `AddIntegrationEventHandler<TEvent, THandler>()` and must commit with `LedgerCommit.HandledEvent` set (stable handler name), so a repeated delivery writes nothing.
- Mongo collections are prefixed by context (`budget_journal`, `budget_buckets`, `inv_journal`). Each context also has `<ctx>_ledger_heads`, `<ctx>_outbox` and `<ctx>_processed_events`.
- Reference data shared by all owners (FX rates, later prices) lives in `ref_` collections and is reached only through `ReferenceCollection<T>`; its types implement `IReferenceDocument` (explicit mapping in `RegisterMapping`, never an owner document).
- Stored events carry a stable event name declared on the type, never the CLR type name. The same holds for subtypes stored in one collection (journal entry types): each has an explicit stable `type` name in the Infrastructure mapping, and a guard test requires one.

## FX rates

- FX rates come only from `IFxRateProvider` (kernel), registered with `AddFxRates()`; its options are in the `FxRates` section and default to Frankfurter with a 5 s limit.
- Current totals use `GetRateAsync` (with its newest-stored fallback); a past date uses `GetRatesOnAsync` (one call for all the dates a request needs: it makes at most one time-series request), whose answer per date is the rates with their rate date or a gap with `fx.rate_unavailable`; a caller never fills a gap with another rate.
- A missing rate concerns one currency only (plan 2 C28): a code that the source leaves out goes to the set's `notPublished`, and a set that says nothing about an asked currency is fetched. A time series only adds to a stored set (`ReferenceCollection.FillMissingAsync`, stored values win). A registered currency code is never removed, and not every currency has 2 decimals (JPY has 0): use `Currency.DecimalPlaces`.

## Budget state and the write path

- Read Budget state only through `BudgetStateLoader` (ledger version first, then settings, buckets, journal; a page of the journal with `LoadJournalPageAsync`, which does not read the whole journal); balances only from `BudgetSnapshot.StateAsOf(today)` (`BudgetState.Replay(buckets, journal, today)`, the one state builder; today from the clock and the owner's settings).
- Every entry command writes through `JournalWriter` (client IDs, consistent state, targets with `Unallocated` on demand, repeat first over the whole group, rules, invariant 1 by one replay with every new entry, one commit); single-bucket commands through its thin `BucketEntryWriter`. The writer's replay checks invariant 4 (`loan.repayment_exceeds_outstanding`) before invariant 1, both with the first day they break.
- Reversals are resolved inside `BudgetState.Replay` (reversed entries and reversals are left out); `Apply` is for effective entries.
- A new journal entry type needs a stable name in `BudgetMongoMapping.JournalEntryTypes` (guard test), a case in `BudgetState.Apply`, a raw-BSON test of its shape, and a case in `JournalEntryDependencies` (`entry.has_dependents`, B5), in `ReverseEntry`'s list of the buckets it touches (`bucket.archived`), and in the journal's mapping and bucket filter (`JournalContractMapping` with `ReferenceOf` and `DomainTypeOf`; `JournalPageQuery.TouchesBucket` in Infrastructure); an unknown type throws in each.

## Budget features as built (phase 2)

- Accounts and reconciliation, steps 3 to 5 (C2 to C4): an `Account` is a mutable document like a bucket; an actual balance is a `BalanceObserved` journal entry (zero or above, moves no money), and an account's balance on a day is its latest observation on or before it. Entries never name an account; reconciliation compares per currency the `Available` of active savings buckets with the accounts' balances, and a difference is resolved by a confirmed `AddAdjustment`, never written automatically. As of a past day it is "as known today" (`BudgetSnapshot.StateOn`: entries dated up to the day plus every reversal), and archived buckets and accounts count when they held money that day (step 4). In stage 2a both were Budget's (`budget_accounts`, `budget_journal`); Budget no longer maps `budget_accounts` or the entry type `BalanceObserved` since step 17.
- As built in plan 2 step 17 (C22): the Accounts context (`src/Accounts`, ARCHITECTURE 14) owns accounts and their balances; Budget holds neither, and its strict reading refuses a stored `BalanceObserved` until the C23 migration has moved a stage 2a database's data (as built in step 18: `src/Tools/FinTrack.Tools.Migrate`, verb `accounts-from-budget`, guard role `Tool`; it reads and writes raw BSON across both contexts, lists owners across owners and then works per owner, and is the only code allowed to delete journal documents). Accounts live in `accounts_accounts` and balances in `accounts_journal` (`AccountsState`, read through `AccountsStateLoader`); its functions are in `src/Api/FinTrack.Api/Accounts/`, registered by `AddAccounts()`, which also registers its validators (the Api guard test covers both Applications). Budget's V1 journal keeps `JournalEntryType.BalanceObserved` and `JournalEntryDto.AccountId` but returns neither. A new Accounts command joins `AccountsModelTests` as a Budget one joins `BudgetModelTests`. Budget reads accounts only through `Accounts.Contracts` (`GetAccounts`, `GetAccountBalancesOn`), never `accounts_*`; Accounts reads owner settings through `GetOwnerSettings` (`Budget.Contracts`). Budget entries never name an account (C3 until C25 stage 3); reconciliation stays in Budget.
- Reconciliation by groups, steps 20 and 21 (C24): buckets name home accounts and an account has a purpose (`Savings`, `Spending`). `ReconciliationParts` is the only place that splits a currency into groups of linked buckets and accounts, the rest and the unlinked spending accounts. A surplus in a group with a spending account is `unbudgeted`, not a difference. The row's `proposedAdjustment` is the rest's; each group has its own. A preselected proposal never targets another part or an archived bucket.
- Reports (C6, C7): month-end figures come from one replay that keeps each month's last state (`BudgetState`, the one state builder), never from stored snapshots; past plan accruals from `PlanSchedule` with today's definitions. Reports are as known today. Their queries and DTOs live in `Budget.Contracts` `V1.Reports`, every field documented. A past rate comes from `IFxRateProvider`'s historical lookup and is never invented: a missing one is a gap with `fx.rate_unavailable`. A report's point for the current month is today, also asked through the historical lookup (never `GetRateAsync`'s fallback). Allocation shares are the exception: a current total with no past point, so they use `GetRateAsync` with its fallback, as the overview does (plan 2 step 23). Net worth per currency is the sum of `Available` over every bucket of it (investment and archived ones included), as on the overview (step 8).
- Plans, pauses, limits and repayment plans are journal entries that move no money (ARCHITECTURE 4.2), never stored documents or bucket fields; a plan, pause or loan is identified by the ID of the entry that created it and derived by replay. Every change to one of them, and every reversal of one, must leave each month before the current one unchanged (invariant 6, `plan.past_period_changed`). Their entry types implement `IDefinitionEntry`, so `JournalWriter` holds them and their reversals to invariant 6 by one generic comparison (`BudgetState.FirstPastPeriodChange`); what a month accrues is decided in one place, `PlanSchedule.Accrual`, where pauses and the limit cap join.

## Contracts, JSON, errors

- Read contracts (`V1`) grow additively only: new properties, enum members, request properties with a default, queries; a rename, removal or change of meaning is a `V2` (ARCHITECTURE 2.6). New properties go last: with a default where one is meaningful, otherwise as a `required` init property in the record body (step 13), never inserted before an existing one.
- `Contracts` never references `Domain`: it has its own copies of enums (same member names, guarded by a test), mapped explicitly in `Application`; IDs travel as `Guid`.
- JSON over HTTP: camelCase, enums as names, dates `yyyy-MM-dd`, months `yyyy-MM` (`YearMonth`), instants ISO 8601 UTC ending in `Z`, **amounts (every `decimal`) as strings** with their exact scale next to their currency code (a `Money` amount always has its currency's decimal places: `"0.00"`, `"50.00"`); one set of serializer options in the kernel (`FinTrackJson.Options`) serves the Api and the Web app, and reading is strict (ARCHITECTURE 2.7). Functions read bodies with `RequestBody.ReadAsync<T>` (an unreadable body is `validation.failed`, rule `JsonFormat`); the Web app calls the Api only through `ApiClient`.
- API errors: RFC 7807 `ProblemDetails` built from `Result` by `ProblemDetailsMapper`, with a stable error code (`bucket.insufficient_funds`) and parameters. The UI maps codes to text.

## Projects

- `FinTrack.Shared.Kernel` has one package, FluentResults: no MongoDB, no mediator library. Anything that needs either goes to `FinTrack.Shared.Infrastructure`, which Domain and Application projects never reference. Do not create a project before the phase that needs it.
