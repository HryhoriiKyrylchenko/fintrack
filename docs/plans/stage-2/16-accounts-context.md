# Step 16. The Accounts context, built beside Budget (C)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/16-accounts-context`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C2](decisions.md#c2), [C22](decisions.md#c22), [C23](decisions.md#c23).
- **Goal:** the Accounts context exists, with all the account behaviour of steps 3 and 4 and fully tested, but not yet wired into the Api. Budget and the app are unchanged.
- **Why split from step 17:** this step only adds code, so `main` stays green and the app is untouched. Step 17 then switches over in one move, and step 17's merge parent is the last build before the extraction, which the developer uses until the migration (C23).
- **What we do (tests first):**
  - *Projects:*
    - `src/Accounts/FinTrack.Accounts.{Domain,Application,Contracts,Infrastructure}` and `tests/FinTrack.Accounts.{Domain.Tests,Application.Tests,Infrastructure.IntegrationTests}`, in the solution.
    - The architecture guard tests recognise the context. `ProjectIdentity` reads it from the name, and the rules do not change. Accounts.Application may reference Budget.Contracts.
  - *Shared pieces:* `EntryInfo`, `EntrySource`, `ReplayOrder` and the note and tag rules are needed by both contexts, and by Investments later (5.2: "same `Source`, `ExternalId` and two-date rules").
    - Recommended: move the Budget-free Domain types to the kernel (a namespace change only; the pinned raw-BSON tests prove the stored format is unchanged). Copy the FluentValidation rules, because the kernel takes no FluentValidation.
    - Settle this with the orchestrator before coding, and record it under "Decided".
  - *Domain:*
    - `Account`, `AccountId`, `AccountKind`, `AccountStatus`;
    - the Accounts journal base and `BalanceObserved`, plus a `Reversal` of its own;
    - `AccountsErrorCodes`, with the same strings as Budget's `account.*`;
    - `AccountsState`: effective observations in replay order, `AccountBalanceOn`, reversed entries and reversals left out. These are the step 3 rules, copied with their property tests.
  - *Application:*
    - `IAccountsStore`, and `AccountsStateLoader` (version, accounts, journal, version);
    - the five commands of step 3, unchanged;
    - `ReverseBalanceObservation`, in the order of the checks of Budget's `ReverseEntry`: `entry.not_found`, `entry.not_reversible` (a reversal), `entry.already_reversed`, `account.archived`; the date and note rules of `ReverseEntry`;
    - "today" from `GetOwnerSettings` (`Budget.Contracts`), so `settings.not_found` answers when it is missing;
    - queries `GetAccounts` (as built), `GetAccountBalanceHistory(accountId)` (newest first, each with `reversedBy?`; `account.not_found`) and `GetAccountBalancesOn(asOf)` (every account with id, name, currency, kind, status, `balance?`, `observedOn?`).
  - *Contracts V1* (`FinTrack.Accounts.Contracts.V1`): every field documented.
    - A test serializes the moved DTOs and Budget's V1 accounts DTOs with the same values and compares the JSON. Step 17 deletes the Budget copies, and the comparison with them.
  - *Infrastructure:*
    - `AccountsMongoMapping`: strict, explicit, with the stable names `BalanceObserved` and `Reversal`;
    - `AccountsCollections`, an index initializer (`replay_order`; no index on `accounts_accounts`, as on `budget_accounts`), `MongoAccountsStore`;
    - `AddAccounts()`, registering ledger `accounts`.
  - *Tests:*
    - the copies of the domain, handler and storage tests of steps 3 and 4 that concern accounts;
    - `AccountsModelTests`: random histories of every Accounts command through the real handlers. They check that an archived account's balance stays zero or absent, that no balance is negative, that repeats are idempotent (invariant 13), and owner isolation. Every command is accepted and rejected somewhere;
    - raw-BSON tests of both journal shapes and the account. **The premise of C23:** a document written by Budget's mapping (step 3) reads with the Accounts mapping, and writing it back gives the same bytes;
    - owner isolation, and the loader reading again when a commit lands between its reads.
- **Done when:** the solution is green; the Api, Budget and the Web app are unchanged; no function is registered for Accounts yet.
- **Depends on:** 15. **Risks:** the mediator source generator in the Api sees no Accounts handler yet, which is fine; the Accounts Application tests send `GetOwnerSettings` to a fake. **Agent:** `ledger` (opus).

## Decided with the developer before the step

Proposed by the orchestrator on 14 Dec 2026 with step 15's kernel move; none of them changes stored data, a contract's meaning or a package.
1. *Kernel* (`FinTrack.Shared.Kernel.Journal`): `EntryInfo`, `EntrySource`, `JournalEntryId`, `ReplayPosition`, `ReplayOrder`, and a new interface `IJournalEntry : IAppendOnlyDocument` (adds `OccurredOn`), which `ReplayPosition.Of` and `ReplayOrder` take instead of Budget's `JournalEntry` (`Sort<TEntry>` keeps the entry type). `EntrySourceSerializer` moves to `Shared.Infrastructure` and is registered once in `MongoSerialization`, because a serializer is registered per CLR type for the whole process and two mappings would register it twice.
   - Budget changes only in `using` lines, Budget's `JournalEntry` implementing `IJournalEntry`, and the serializer's registration. Its behaviour, stored format and JSON stay as they are: the pinned raw-BSON and JSON tests pass unchanged. That is what "Budget unchanged" means here.
   - Not moved: Budget's `JournalEntry` base and `Reversal`. A class map is also registered per CLR type for the whole process, so each ledger's mapping owns its own root; and the `private protected` constructor keeps each hierarchy closed to its context.
2. *Accounts journal:* its own base `AccountsJournalEntry` (`private protected` constructor, implements `IJournalEntry`), with `BalanceObserved` and `Reversal` in `FinTrack.Accounts.Domain.Journal`. `AccountsMongoMapping` writes the same elements in the same order, the root writes `type`, and the stable names are `BalanceObserved` and `Reversal`. Budget's and Accounts' maps can live in one process (the premise test now, the Tool in step 18), because the driver resolves a discriminator among the types assignable to the nominal type; the premise test proves it.
3. *"Today":* the Accounts handlers take `ISender` and send `GetOwnerSettings`; a missing setting answers `settings.not_found`. The Application tests use a hand-written `FakeOwnerSettingsSender : ISender` that answers only `GetOwnerSettings` (settable settings, or none) and throws for every other message. The guard tests need no new rule: Application → another context's Contracts is already allowed, and `ProjectIdentity` reads the context from the name. A test checks that Accounts.Application references Budget.Contracts and nothing else of Budget.
4. *Duplicated tests:* the Accounts copies are the keepers. Each copied test class starts with `// Copy of <Budget test class>; step 17 deletes the Budget original.` The Result note lists each Budget original beside its copy, so step 17 deletes exactly those (and the JSON comparison test with Budget's V1 DTOs). The Budget tests are not edited.
5. *`AccountsModelTests`:* the generator and coverage check of `BudgetModelTests`, with the commands `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount`, `RecordAccountBalances`, `ReverseBalanceObservation`, through the real handlers on an in-memory store with two owners. Checked after every command: a balance on any day equals a walk of the effective observations that does not use `AccountsState`; no balance is negative; an archived account's latest balance is zero or absent; a repeated command is idempotent or `entry.id_reused` (invariant 13); the other owner's documents are untouched; `GetAccounts`, `GetAccountBalanceHistory` and `GetAccountBalancesOn` agree with the walk. Every command is accepted and rejected somewhere. Run once with `CsCheck_Time=20`; the time is reported.
6. *Verification without an end-to-end run:* Debug and Release builds with 0 warnings; the full suite in Release; 3 to 5 hand mutations in the new Domain and Application code (by a `test-writer`); the C23 premise test: a document written by Budget's mapping, read and rewritten by the Accounts mapping, gives the same bytes, for an account, an observation with and without its optional fields, and a reversal.

## Result

- **Built** (by `ledger` on Opus):
  - The kernel's `FinTrack.Shared.Kernel.Journal`: `EntryInfo`, `EntrySource`, `JournalEntryId`, `ReplayPosition`, `ReplayOrder` (moved; only the namespace line changed) and the new `IJournalEntry`. `EntrySourceSerializer` moved to `Shared.Infrastructure` and is registered once in `MongoSerialization`.
  - `src/Accounts/FinTrack.Accounts.{Domain,Application,Contracts,Infrastructure}` and `tests/FinTrack.Accounts.{Domain.Tests,Application.Tests,Infrastructure.IntegrationTests}`, in the solution:
    - Domain: `Account`, `AccountId`, `AccountKind`, `AccountStatus`, `AccountsJournalEntry`, `BalanceObserved`, `Reversal`, `AccountsErrorCodes`, `AccountsState`.
    - Application: `IAccountsStore`, `AccountsStateLoader`, `AccountsJournalWriter`, the five commands of step 3, `ReverseBalanceObservation`, the queries `GetAccounts`, `GetAccountBalanceHistory` and `GetAccountBalancesOn`, `OwnerToday` (sends `GetOwnerSettings`), copies of the name, note and tag rules.
    - Contracts V1, every field documented; Infrastructure: `AccountsMongoMapping`, `AccountsCollections`, the `replay_order` index initializer, `MongoAccountsStore`, `AddAccounts()` (ledger `accounts`).
  - Budget changed only in `using` lines, `JournalEntry : IJournalEntry`, the serializer's registration, `GetJournalHandler`'s `OrderDescending<JournalEntry>` (inference would otherwise pick `IJournalEntry`) and one qualified `JournalEntryId` in `PlanHandlerTests`. The Api and the Web app are unchanged; no Accounts function is registered.
- **Refines the decided block** (each agreed by the review):
  - Budget tests changed only as above, never marked.
  - `EntryInfoTests` moved to `FinTrack.Shared.Tests/Journal` (kernel-only); `ReplayPositionTests` stays in Budget, because it orders real Budget entries.
  - The order of checks follows Budget: load, then settings, then the account and entry checks, then the repeat check. `GetAccounts` without settings lists the accounts without balances, as Budget does; `GetAccountBalancesOn` needs no settings, because the caller supplies the day. `ReverseBalanceObservation` checks as `ReverseEntry` does, without its dependents and bucket checks.
  - The C23 premise test compares the bytes after a store and read back, because MongoDB moves `_id` to the front on insert; the Budget original goes through the same insert. It covers an account, an observation with and without its optional fields and with an external ID (rewritten through both mappings in one process), and a reversal, and replays the copied documents to the balances Budget had, day by day.
  - The Accounts integration tests reference `Budget.Infrastructure` (the real settings handler and the premise test). Their databases are `fintrack_accounts_*`, a new prefix of leftover test databases.
- **For step 17** (Budget originals and their Accounts copies; each copy starts with a "step 17" comment):
  - delete: `Budget.Domain.Tests.Accounts.AccountTests`, `.Accounts.StoredAccounts`, `.Journal.BalanceObservedTests`, `.State.AccountBalanceTests`; `Budget.Application.Tests.Accounts.AccountHandlerTests`, `.AccountValidatorTests`, `.AccountContractEnumTests`, `.RecordAccountBalancesHandlerTests`; `Budget.Infrastructure.IntegrationTests.Accounts.AccountStorageTests`, `.Accounts.AccountLifeCycleTests` (both tests), `.Journal.BalanceObservedStorageTests`; and `Accounts.Application.Tests.Contracts.MovedContractJsonTests`;
  - change rather than delete (their account parts have copies): `BudgetStateLoaderTests` and `StateKeepsChangingTests` (copied as `AccountsStateLoaderTests` and `StateKeepsChangingTests`), `BudgetModelTests` (rebuilt as `AccountsModelTests`), Budget's `OwnerIsolationTests` (rebuilt in Accounts), and `ReadScenario.Observe`, `MonthEndHistories`/`MonthEndPropertyTests`, `ReconciliationPropertyTests`, the Api's `AccountFunctionTests`.
- **Review:** `code-reviewer`, one round: APPROVE WITH NITS. The MINOR (step 17 markers missing on `MovedContractJsonTests` and `OwnerIsolationTests`, and an incomplete note on `AccountLifeCycleTests`) was fixed. NITs left open:
  - `OwnerToday.TodayIn` repeats Budget's `OwnerSettings.Today` (Accounts may not reference Budget.Domain); a test tying the two together would catch drift.
  - Every Accounts command reads Budget's whole state through `GetOwnerSettings` to learn "today". Correct as C22 decided; for the replay-timing check, a settings-only read in Budget would remove it if measurements ask for it.
  - `AccountsModelTests` repeats only identical commands, so `entry.id_reused` is covered by the handler tests, as in `BudgetModelTests`.
- **Verified:**
  - Debug and Release builds with 0 warnings; `dotnet build --no-incremental` after the mutations 0 warnings.
  - Full suite in Release: 4315 tests (4312 passed, 3 explicit skipped); 218 new. Shared.Tests 600 and Budget.Domain.Tests 513 after the move of `EntryInfoTests` (35 tests).
  - `AccountsModelTests` with `CsCheck_Time=20`: 41.9 s for its two tests (5.6 s normally); every command accepted and rejected somewhere.
  - Hand mutations (by `test-writer`), all caught: `AccountsState`'s "on or before the day" made "before" (Domain.Tests 2, Application.Tests 5 including the model test); a reversed observation still counting (Domain.Tests 4); `entry.already_reversed` never firing (Application.Tests 4); a positive balance reaching `Archive` as none (Application.Tests 5); `balance` stored as `amount` (Infrastructure.IntegrationTests 7, two of them premise tests).
  - `git diff --check main` clean; LF endings; no new characters above U+007F in the new files.
- **Not verified:** no end-to-end run (nothing is wired into the Api until step 17); CI (runs on the pull request).

*Merged as PR #100 (`ebf28c4`); CI green on the pull request and on `main` (4315 tests, 3 explicit skipped).*
