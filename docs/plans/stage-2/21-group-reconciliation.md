# Step 21. Reconciliation by groups of linked accounts (C)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/21-group-reconciliation`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C4](decisions.md#c4), [C24](decisions.md#c24).
- **Goal:** each group of buckets and their home accounts is compared on its own, spending accounts show unbudgeted money, and without home accounts and spending accounts every figure is the same as in step 4.
- **Why C:** a new calculation whose mistakes (a node in two groups, a surplus counted as both difference and unbudgeted, a proposal aimed outside its group) would read as plausible figures.
- **What we do (tests first):**
  - *`ReconciliationParts` (Application, pure):*
    - from the counted buckets (with `Available` on `asOf` and today's home accounts) and the counted accounts (balance on `asOf`, purpose), per currency, build: the groups (connected components), the rest, and the unlinked spending accounts;
    - apply each part's rules (C24);
    - deterministic order: groups ordered by their oldest bucket (UUIDv7), and buckets and accounts within a group by creation.
  - *`GetReconciliationHandler`* uses it.
    - Additive DTO: `ReconciliationDto.unbudgeted` and `groups`; `ReconciliationGroupDto` (`bucketIds`, `accounts`, `bucketsAvailable`, `difference?`, `unbudgeted`, `reason?`, `proposedAdjustment?`); `ReconciliationAccountDto.purpose`. Every field documented.
    - The currency row's existing fields are the totals of C24. The DTO docs say that past days use today's home accounts.
  - *Proposals:* per group as C24 says. The rest keeps step 4's rule, and the decrease trial of step 4 is reused for both.
  - *Hand-computed tests:*
    - two buckets sharing one account;
    - one bucket over two accounts;
    - a chain (A at X, B at X and Y);
    - a spending account as a home account, with a surplus (unbudgeted) and with a shortfall (difference);
    - an unlinked spending account;
    - an archived home account treated like any archived account: counted only on a day it held money (step 4);
    - an archived bucket counted on a past day;
    - a part with a missing balance (that part's reason; the row's difference absent);
    - `Unallocated` in a group.
  - *Properties (CsCheck, `InMemoryBudget` with the real handlers of both contexts):*
    1. With no home accounts and no spending accounts, the answer equals step 4's. Keep step 4's handler in the test project as the oracle.
    2. The groups, the rest and the unlinked spending accounts partition the counted nodes. A shuffled input gives the same answer.
    3. When no balance is missing, accounts - buckets = difference + unbudgeted, per currency.
    4. Writing a preselected group proposal through the real `AddAdjustment` dated `asOf` makes that group's difference zero and leaves every other part unchanged. A decrease that is not preselected is refused there with `bucket.insufficient_funds`.
- **Done when:** scenario rows 19 to 21 hold in handler tests, in the variant run right after row 11 that step 22's file states (row 19 without new balances: group {Cushion, Car / Main} buckets 13 580,00, accounts 12 580,00, difference -1 000,00, Cash unbudgeted 1 000,00; row 20 13 580,00 / 13 580,00, difference 0,00; row 21 unchanged); the pinned JSON of step 4 holds with the new fields at their defaults; the properties also run with `CsCheck_Time=20`.
- **Depends on:** 20. **Agent:** `implementer` (a read-only query over existing state; the property tests carry the risk).

## Decided before the step (orchestrator; refines the decided block)

1. **Proposal target.** `ProposedAdjustmentDto` gains a last, optional `BucketId` (`Guid?`, default null): a group's only bucket. At most one of `Unallocated` and `BucketId` is set, as `AddAdjustmentRequest` expects. A group that holds `Unallocated` uses `Unallocated`.
2. **An archived bucket is never preselected**, for an increase or a decrease: `AddAdjustment` refuses it (`bucket.archived`). "The group's only bucket" counts every bucket of the group, archived ones included.
3. **The rest preselects `Unallocated` only when that bucket is not in a group** (it is in the rest, or does not exist yet). Otherwise the adjustment would change the group and leave the rest's difference. The proposal is then given with no bucket preselected.
4. **Missing balances.** A part with an active account without a balance has `difference` null, `unbudgeted` zero and no proposal. An unlinked spending account without a balance also leaves the row's `difference` out (C4: all or nothing).
5. **The row's reason:** `reconciliation.balance_missing` when any counted active account has no balance, otherwise `reconciliation.no_accounts` when the rest has buckets and no account, otherwise null. Empty buckets alone are settled (difference zero) when the currency has any counted account (the developer's decision after the review; at first even empty ones gave the reason). In step 4 the two exclude each other, so its answers do not change.
6. **The row's `unbudgeted`** sums what is known: the groups' and the unlinked spending accounts' with a balance. With `balance_missing` it may be partial; the DTO docs say so.
7. **The row's `proposedAdjustment`** is the rest's, also when another part leaves the row's `difference` null, and also when the row's `difference` is zero because parts cancel out.
8. **`ReconciliationGroupDto.accounts`** is a list of `ReconciliationAccountDto`, as on the row (the IDs, balances and dates; C24's `accountIds` are in it). A group has no account total field, like the row.
9. **Order.** Groups by their oldest bucket's ID; buckets within a group by ID (UUIDv7); accounts keep the order of `GetAccountBalancesOn` (creation, then ID), as on the row.
10. **Uncounted nodes have no links.** A bucket whose home accounts are all uncounted is in the rest; an account named only by an uncounted bucket is in the rest, or unlinked spending.
11. **`ReconciliationAccountDto.purpose` has its own enum**, `ReconciliationAccountPurpose` (`Savings`, `Spending`) in `Budget.Contracts.V1.Reconciliation`: a `Contracts` project references nothing besides the kernel (ARCHITECTURE 2.6). The handler maps it explicitly from `AccountPurpose`, and a test guards that the member names match.

## Result (23 Dec 2026)

- **Built:** `ReconciliationParts` (Application, pure) splits a currency into groups, the rest and the unlinked spending accounts; `GetReconciliationHandler` uses it and makes one proposal per part. Additive DTO: `ReconciliationDto.unbudgeted` and `groups`, `ReconciliationGroupDto`, `ReconciliationAccountDto.purpose`, `ProposedAdjustmentDto.bucketId`. ARCHITECTURE 4.8, C24 and DECISIONS are updated; step 22's file lists what the Reconcile page must handle.
- **Decisions:** the numbered list above, each confirmed by the review. Besides: `Unbudgeted` is `required` (`Money` has no default), so the oracle sets it to zero.
- **Verified:**
  - Full Release suite: total 4403, failed 0, skipped 3 (step 20: 4353). The property tests and `BudgetModelTests` with `CsCheck_Time=20`: 16, 0 failed.
  - Rows 19 to 21 in step 22's variant hold in handler tests and through the Api on `fintrack_e2e_2_step21` (by `test-writer`, dropped afterwards). 91 checks, with edge cases: a surplus written back to a group's only bucket, `Unallocated` in a group, spending accounts in a group, missing balances, archived nodes on a past day, a refused decrease. The Reconcile page loads with groups present.
  - Hand mutations, each caught: a surplus unbudgeted without a spending account; links through uncounted accounts; the row's `unbudgeted` without the unlinked spending accounts; the rest always naming `Unallocated`; no check for an archived target. The second was caught by one random property only, so `AnUncountedHomeAccountSharedByTwoGroups_DoesNotJoinThem` was added.
  - Review: approved, no CRITICAL or MAJOR finding. Fixed: the property now checks the rest's amount beside groups, a coverage test for the histories without links, gaps in ARCHITECTURE 4.8 and in step 22's notes. That coverage test showed that random histories never reach a difference of zero, so property 1 now also compares after writing each preselected proposal.
- **Decided by the developer after the review:** an empty bucket without a home account (an old `Unallocated`, for example) no longer hides the currency's total (point 5), and `.claude/rules/backend.md` describes steps 20 and 21.
- **Not verified:** the empty-bucket rule end to end (it came after the end-to-end run; unit tests cover it); the property histories never archive a bucket or account (hand tests and the end-to-end run cover it); nothing new is shown in the Web app until step 22.
- *Merged as PR #111 (`e0d90a8`); CI green on the pull request and on `main` (4403 tests, 3 explicit skipped).*
