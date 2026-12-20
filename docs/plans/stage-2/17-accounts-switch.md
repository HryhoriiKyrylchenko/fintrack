# Step 17. Switch to the Accounts context; Budget without accounts (C)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/17-accounts-switch`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C4](decisions.md#c4), [C22](decisions.md#c22), [C23](decisions.md#c23).
- **Goal:** the Api serves accounts from the Accounts context. Budget no longer knows accounts or observations. Reconciliation reads balances through `GetAccountBalancesOn`. Every answer has the same JSON as before for the same data.
- **What we do (tests first):**
  - *Api:*
    - `AddAccounts()` in `ApiComposition`;
    - the six account functions move to `src/Api/FinTrack.Api/Accounts/` with their routes unchanged;
    - new `GetAccountBalanceHistoryFunction` (`GET /v1/accounts/{id}/balances`) and `ReverseBalanceObservationFunction` (`POST /v1/accounts/balances/reversals`);
    - the Api tests move to `FinTrack.Api.IntegrationTests/Accounts/`, and their pinned JSON stays unchanged.
  - *Budget loses:*
    - Domain: `Accounts/`, `BalanceObserved`, the observations in `BudgetState` (`AccountBalanceOn`, `ObservedBalance`), and the `account.*` codes (`reconciliation.*` stay);
    - Application: `Accounts/`, `IBudgetStore.GetAccountsAsync`, `BudgetSnapshot.Accounts` and `FindAccount`; the loader reads version, settings, buckets, journal, version; `ReverseEntry`'s account check; the `BalanceObserved` cases of `GetJournalHandler`, `JournalContractMapping` and `JournalEntryDependencies`;
    - Contracts: V1 `Accounts`;
    - Infrastructure: the mapping of `budget_accounts`, the stable name `BalanceObserved`, `BudgetCollections.Accounts`;
    - tests: the account commands in `BudgetModelTests`, and the tests that step 16 copied.
  - *Budget V1 keeps (C22):* `JournalEntryType.BalanceObserved` and `JournalEntryDto.AccountId`, their docs saying they are not returned (C25 stage 3 for `AccountId`). The pinned journal JSON is unchanged.
  - *Reconciliation:*
    - `GetReconciliationHandler` sends `GetAccountBalancesOn(asOf)`. The step 4 rules hold unchanged: who counts, the reasons, the proposal and its trial.
    - Its handler tests and `ReconciliationPropertyTests` get an in-memory Accounts side that answers the query. `InMemoryBudget` gains a fake Accounts query backed by the real Accounts handlers, so the property still writes real observations.
  - *The migration window (C23):* a test pins that a `budget_journal` holding a `BalanceObserved` fails to read (strict reading) and nothing is written.
  - *Web, compile only:*
    - the namespaces of the Accounts DTOs change;
    - the Journal no longer receives balance rows (their code is removed in step 19);
    - reversing a recorded balance in the UI is unavailable until step 19. The Result note says so.
  - *Docs:* GETTING-STARTED and README warn that a database used with stage 2a needs the migration of step 18 before it is used with this build, and say which commit to stay on meanwhile.
  - *Docs:* ARCHITECTURE 2.2, 2.3, 2.6, 4.2, 4.8, 7, 14 and `.claude/rules/backend.md`: "as planned" → "as built in step 17" for the Accounts context, its collections and contracts, and Budget's V1 members no longer returned (C22). Remove `BalanceObserved` from the 4.2 table, its zero-balance exception and the stored-shape list, leaving a pointer to section 14.
- **Done when:**
  - the pinned JSON of accounts, reconciliation and journal is unchanged;
  - `BudgetModelTests` passes once with `CsCheck_Time=20` (Budget changed);
  - end to end on `fintrack_e2e_2_step17`: create accounts, record balances, reverse one through the new route, read an account's history, reconcile (scenario rows 8 to 10 through the Api), and the Budget journal holds no observation;
  - the Result note records the merge commit of step 16 as **the last build before the extraction** (C23).
- **Depends on:** 16. **Risks:** a handler sending a query of another context through the mediator inside the Api; Budget's reconciliation reads two ledgers at their own versions (C22: advisory). **Agent:** `ledger` (opus).

## Result

- **Built** (by `ledger` on Opus, in two slices):
  - *Budget without accounts:* Domain, Application, Contracts and Infrastructure no longer know accounts or observations (`Accounts/`, `BalanceObserved`, the observations in `BudgetState`, the `account.*` codes, `IBudgetStore.GetAccountsAsync`, `BudgetSnapshot.Accounts`, `FindAccount`, the mapping of `budget_accounts`, the stable name `BalanceObserved`, `BudgetCollections.Accounts`). The loader reads version, settings, buckets, journal, version. Step 16's Budget originals are deleted and its "step 17" markers removed. V1 keeps `JournalEntryType.BalanceObserved` and `JournalEntryDto.AccountId`, documented as not returned (C22).
  - *Reconciliation:* `GetReconciliationHandler(loader, clock, ISender)` sends `GetAccountBalancesOn(asOf)` after Budget's own checks (settings, day not after today) and passes a failure on as it is; rows keep the query's order (creation time, then ID). The step 4 rules are unchanged. Six new `GetReconciliationHandlerTests`.
  - *Api:* `AddAccounts()` in `ApiComposition`; the six account functions in `src/Api/FinTrack.Api/Accounts/` with their routes unchanged; new `GetAccountBalanceHistoryFunction` (`GET /v1/accounts/{id}/balances`) and `ReverseBalanceObservationFunction` (`POST /v1/accounts/balances/reversals`). `AccountFunctionTests` moved to `Api.IntegrationTests/Accounts/` (35 → 49 tests).
  - *The migration window (C23):* `MigrationWindowTests` (Budget.Infrastructure, 2) and `MigrationWindowFunctionTests` (Api, 2): a `budget_journal` holding a `BalanceObserved` fails to read with a `BsonSerializationException` naming it, and nothing is written.
  - *Test helper:* `AccountsSide` (Budget.Application.Tests): a ledger, store and sender over the real Accounts handlers, used by `InMemoryBudget.Accounts` and `ReadScenario.Accounts`.
  - *Web:* compile only (namespaces of the Accounts DTOs). The Journal no longer receives balance rows. **Reversing a recorded balance in the UI is unavailable until step 19**; the Api route exists.
  - *Docs:* README and GETTING-STARTED warn that a database used with stage 2a needs step 18's migration first, to stay on `ebf28c4` meanwhile and not to create accounts with this build in the meantime; ARCHITECTURE 2.2, 2.3, 2.6, 4.2, 4.8, 14 and `.claude/rules/backend.md` say "as built in step 17". ARCHITECTURE 7 is unchanged (invariants 3 and 12 already describe C23).
  - **The last build before the extraction (C23) is the merge commit of step 16: `ebf28c4` (PR #100).**
- **Refines the decided block** (each accepted by the review):
  1. `AccountsSide` is a new helper rather than step 16's `InMemoryAccounts`, which is internal to Accounts.Application.Tests.
  2. `BudgetModelTests` checks that no Budget command writes to Accounts (and `InMemoryBudget.CommitAsync` refuses a commit to another ledger), and that no journal page returns `BalanceObserved` or a non-null `AccountId`. `MonthEndHistories`' generator keeps the reversal share at 2 in 28.
  3. `ReadContractTests` allows exactly one contract entry type without a stored name, `BalanceObserved` (C22).
  4. Accounts' `MigrationPremiseTests` writes the stage 2a documents by hand, element for element as `main`'s raw-BSON tests pin them, because Budget's types are gone; the replay compares with hand-derived balances. Same 6 tests.
  5. A second migration-window test runs in the Api process, where both mappings know a type named `BalanceObserved`; Budget's reads and writes throw, and nothing changes in `budget_*` or `accounts_*`. The 500 comes from the middleware, pinned elsewhere.
  6. The "Done when" item "the pinned journal JSON is unchanged" has one exception: the pin of a `BalanceObserved` in the Budget journal (`TheJournal_ShowsABalance_WithItsAccount_AndAZeroAsAString`) cannot stay, because Budget no longer returns it (C22). It is replaced by a pin of the same observation in the new history route plus an empty Budget journal. Every other pinned JSON string is byte-identical.
  7. The Api reconciliation tests go through the real source-generated mediator with `AddAccounts()` (the step's named risk).
  8. **The migration window is not write-proof for `CreateAccount`** (found in review): on an unmigrated database Budget's screens fail and save nothing, but `POST /v1/accounts` succeeds and writes `accounts_*`, and step 18's closure check would then refuse that owner. Kept as it is (making it fail would couple Accounts to Budget's settings and change a command C22 keeps); the docs warn against it, `TheKnownGap_CreatingAnAccountInTheWindow_Succeeds_AndWritesOnlyToAccounts` pins it, and step 18's file has a note asking its closure refusal to name the case and the way back.
- **Review:** `code-reviewer`, two rounds. Round 1, CHANGES REQUIRED: the MAJOR above (fixed as in 8), a MINOR (the window tests accepted any exception; now `BsonSerializationException` naming `BalanceObserved`) and three NITs (a model check that could not fail; two doc wordings; two present-tense statements about steps 19 and 30), all fixed. Round 2, APPROVED, with two NITs (the step 18 note's place in its list; a double blank line), fixed.
- **Verified:**
  - Release build with 0 warnings; Debug build with 0 warnings before the review fixes.
  - Full suite in Release after the review fixes: 4196 tests (4193 passed, 3 explicit skipped); Api.IntegrationTests 347 again after the last NITs.
  - `BudgetModelTests` with `CsCheck_Time=20`: passed (42.2 s).
  - End to end on `fintrack_e2e_2_step17` through the Api (by `test-writer`): 4 accounts created, balances recorded, one reversed through the new route, history read through the new route (the reversed observation carries `reversedBy` and no longer counts), scenario rows 8 to 10 reconciled as written. Edge cases: a repeat reversal 422 `entry.already_reversed`, a reversal of a reversal 422 `entry.not_reversible`, an unknown or Budget entry ID 404 `entry.not_found`, an unknown account's history 404 `account.not_found`, a future day 422 `entry.date_in_future`. The Budget journal held 14 entries, none `BalanceObserved`, no `accountId`; no `budget_accounts` collection; `accounts_journal` held 5 entries. The Reconcile page at 360 px dark and 1280 px light shows the result.
  - Hand mutations (by `test-writer`), all caught: the reconciliation asking for the day before (Budget.Application.Tests 9); a failure of `GetAccountBalancesOn` swallowed (1, `AFailureOfTheAccountsQuery_IsPassedOnAsItIs`); a failed reversal answered 204 (Api.IntegrationTests 6); the history ignoring the route ID (3).
  - `git diff --check main` clean.
- **Not verified:** another owner's account through the Api (the local auth knows one owner; covered by the integration tests); reversing a balance in the UI (step 19); CI (runs on the pull request).
- *Merged as PR #103 (`f201d3f`); CI green on the pull request and on `main` (4196 tests, 3 explicit skipped).*
