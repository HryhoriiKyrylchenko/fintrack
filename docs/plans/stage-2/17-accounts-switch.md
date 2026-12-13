# Step 17. Switch to the Accounts context; Budget without accounts (C)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/17-accounts-switch`.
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
