# Step 20. Home accounts and account purpose, back end (M)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/20-home-accounts`.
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

## Result

- **Built** (two `ledger` calls on Sonnet, Accounts first, then Budget; the review's fixes by a third `ledger` call and the orchestrator):
  - *Accounts:* `AccountPurpose` (Domain and `Accounts.Contracts.V1`), `Account.Purpose` with `SetPurpose`; `CreateAccount` gains `Purpose` (default `Savings`, part of the repeat comparison); `SetAccountPurpose` + `POST v1/accounts/{id}/purpose` (204); `purpose` last on `AccountDto`, `AccountBalanceOnDto` and `CreateAccountRequest`; stored as `purpose`, last, not written when `Savings`; `AccountsModelTests` covers the command; ARCHITECTURE 14.2.
  - *Budget:* `Bucket.HomeAccountIds` with `EnsureCanHaveHomeAccounts` and `WithHomeAccounts`; `SetBucketHomeAccounts` (the handler reads `GetAccounts(IncludeArchived: true)` through `Accounts.Contracts`), `POST v1/buckets/{id}/home-accounts` (204); `BucketDto.HomeAccountIds` (body `init` property, serialised last, `[]` when none); stored as `homeAccountIds`, not written when empty; `bucket.home_accounts_not_allowed` (422) with its resource text; `BudgetModelTests` covers the command; ARCHITECTURE 4.1.
- **Refines the decided block** (each agreed by the review):
  1. `SetAccountPurpose` refuses an archived account even when the purpose is unchanged (the step file's order), as `SetBucketHomeAccounts` checks `bucket.archived` first; `RenameAccount`'s older order (a same-name rename succeeds first) is not copied.
  2. `Account.Create` and `HasDefinition` take `purpose` (first with a default of `Savings`; required after the review, so the repeat comparison cannot silently leave it out).
  3. Home accounts are stored sorted ascending, without duplicates; "unchanged" is the same set in any order.
  4. The account checks run before the "unchanged" check: re-sending a set that holds an account archived since is `account.archived`; the stored set keeps it until the owner sends the remaining accounts or `[]` (C24; ARCHITECTURE 4.1 says so).
  5. Budget repeats the strings `account.not_found`, `account.archived`, `account.currency_mismatch` in `BudgetErrorCodes` (no reference to Accounts' Domain).
  6. More than 10 IDs is `validation.failed` (400) with rule `MaxAccounts`, checked before `DistinctAccounts`; both in the handler, after the bucket checks, so the C24 order holds. `GetAccounts` is not called for an empty list.
  7. Archive, unarchive and rename keep both new fields.
- **Review:** `code-reviewer`, one round: APPROVE WITH NITS, no CRITICAL or MAJOR. Fixed: the model test did not check that an accepted `SetAccountPurpose` (and a same-name `RenameAccount`) writes nothing when unchanged (MINOR; now version +1 exactly when changed, proven by making the handler always commit); ARCHITECTURE 4.1 did not state decisions 4 and 6 (MINOR); `purpose` optional on the domain methods (NIT); a stored `homeAccountIds: null` was not pinned (NIT; it reads as an empty set, as `MapOptional` reads null); the 14.2 command list and the Budget Application project comment (NIT). Moved to step 22: the texts of `account.archived` and `account.currency_mismatch` were written for balances and read wrongly for home accounts (MINOR); a note in step 22's file says to reword them with the UI that shows them.
- **Verified:**
  - Release build 0 warnings; `dotnet test` (Release) total 4353, failed 0, skipped 3 (main: 4270). `BudgetModelTests` and `AccountsModelTests` with `CsCheck_Time=20` pass.
  - End to end on `fintrack_e2e_2_step20` (by `test-writer`, dropped afterwards), 49 checks through the Api: both commands accepted; an unchanged purpose and the same set in another order write nothing (versions unchanged); `[]` clears and leaves no stored element; every refusal with its code and status (invalid enum 400, unknown 404, archived account 422 also when unchanged, more than 10 and duplicates 400, currency mismatch 422, investment bucket 422 also with `[]`, archived bucket 422, unknown bucket 404); `CreateAccount` with and without `purpose`, and a repeat with another purpose `account.id_reused`. Documents inserted in the shape stored before this step read as `Savings` and an empty set, and later edits and no-ops add no element. The Accounts and Buckets pages still load (1280 px light).
  - Hand mutations, each caught: the archived-account check dropped in `SetBucketHomeAccounts` (`SetBucketHomeAccountsHandlerTests`, `BudgetModelTests`); every bucket kind allowed (`HomeAccountsTests`); `SetAccountPurpose` always commits (`AccountHandlerTests`, and after the review `AccountsModelTests`); `purpose` written when `Savings` (`AccountStorageTests`, `MigrationPremiseTests`); `homeAccountIds` written when empty (`BucketStorageTests`, `BucketHandlerTests`). Afterwards `dotnet build --no-incremental` 0 warnings.
  - LF endings, `git diff --check` clean.
- **Not verified:** home accounts on `Unallocated` end to end (`Unallocated` is created lazily; covered by `SetBucketHomeAccountsHandlerTests`, `HomeAccountsTests` and `JsonResponseTests`); `purpose` on `GetAccountBalancesOn` rows end to end (no Api function; covered by `AccountsModelTests`); screenshots at 360 px or dark (no UI change).
- *Merged as PR #110 (`a78d788`); CI green on the pull request and on `main` (4353 tests, 3 explicit skipped).*
