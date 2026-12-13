# Step 21. Reconciliation by groups of linked accounts (C)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/21-group-reconciliation`.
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
