# Step 20. Home accounts and account purpose, back end (M)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/20-home-accounts`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C24](decisions.md#c24), [C22](decisions.md#c22).
- **Goal:** a bucket names where its money is, and an account says whether it is for saving or spending (C24). Reconciliation does not use them yet (step 21).
- **What we do (tests first):**
  - *Budget:*
    - `Bucket.HomeAccountIds`: a set of account IDs (`Guid`, since Domain cannot reference `Accounts.Contracts`), `MapOptional`, written only when not empty;
    - raw-BSON tests, and buckets of 1a, 1b and 2a read unchanged;
    - `SetBucketHomeAccounts(bucketId, accountIds)` under the ledger version, with the C24 checks in this order: `bucket.not_found`, `bucket.archived`, `bucket.home_accounts_not_allowed`, `validation.failed` (`DistinctAccounts`, at most 10), then for each account `account.not_found`, `account.archived`, `account.currency_mismatch`;
    - the accounts come from `GetAccounts(includeArchived: true)` (`Accounts.Contracts`);
    - an unchanged set writes nothing;
    - `BucketDto.homeAccountIds` (additive, last, an empty list when none);
    - the function `POST /v1/buckets/{id}/home-accounts`;
    - the command joins `BudgetModelTests`, with the fake Accounts query of step 17.
  - *Accounts:*
    - `Account.Purpose` (`Savings`, `Spending`), `MapOptional` and written only when `Spending`;
    - raw-BSON tests, and migrated accounts read as `Savings`;
    - `CreateAccount` gains an optional `purpose` (default `Savings`). The repeat comparison includes it, so a different purpose is `account.id_reused`;
    - `SetAccountPurpose` (`POST /v1/accounts/{id}/purpose`): an archived account is `account.archived`; the same purpose writes nothing;
    - `AccountDto.purpose`, and `purpose` on the rows of `GetAccountBalancesOn`;
    - `AccountsModelTests` joins.
  - *New code:* `bucket.home_accounts_not_allowed` (422), with its resource text and its `KnownCodes` entry.
- **Done when:** both commands are accepted and refused end to end on `fintrack_e2e_2_step20`; both model tests cover them, `BudgetModelTests` once with `CsCheck_Time=20`; stored documents of earlier steps read unchanged.
- **Depends on:** 18 (the developer's data is migrated before new optional fields are written). **Agent:** `ledger` (both ledgers' write paths, C22; Opus not needed: no new calculation).
