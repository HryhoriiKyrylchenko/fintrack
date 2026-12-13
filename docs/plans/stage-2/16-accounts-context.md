# Step 16. The Accounts context, built beside Budget (C)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/16-accounts-context`.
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
