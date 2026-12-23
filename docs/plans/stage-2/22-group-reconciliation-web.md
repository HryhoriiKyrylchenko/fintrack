# Step 22. Web: home accounts, purpose and group reconciliation (C)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/22-group-reconciliation-web`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C24](decisions.md#c24), [C4](decisions.md#c4).
- **Goal:** the owner sets where each bucket's money is and which accounts are for spending, and the Reconcile page compares group by group (C24).
- **What we do (tests first, `FinTrack.Web.Tests`):**
  - *Bucket menu: "Home accounts".* A multi-select of the active accounts in the bucket's currency, also for `Unallocated`. It is not offered for investment buckets. A refusal shows its code's text.
  - *Account dialog:* the purpose (Savings by default, Spending), shown on the Accounts tab as a chip.
  - *Reconcile page, per currency:*
    - the totals as today, plus an "Unbudgeted" line when it is not zero;
    - each group as its own block, named by its buckets and accounts, with its sides, difference or reason, and a *Resolve* button. *Resolve* opens the adjustment form prefilled, as step 5 does, with the bucket choice limited to the group's buckets when nothing is preselected;
    - the rest as today;
    - a caption: "Past days use today's home accounts".
  - *Plain classes:* `HomeAccountsForm` and `ReconciliationView`'s groups.
  - *From step 21 (the page as built in step 5 assumes one part per currency):*
    - the row's `proposedAdjustment` is the rest's. It can be there while the row's difference is null or zero, so its *Resolve* belongs to the rest, not to the totals;
    - accounts minus buckets is now the difference plus `unbudgeted`, so the totals add up only with the "Unbudgeted" line. With `balance_missing`, `unbudgeted` may be partial;
    - a proposal names a group's only bucket in `bucketId`; `ReconcileAdjustment` reads only the row's proposal and `unallocated` today;
    - when `Unallocated` is in a group, the rest's proposal names no bucket, also for an increase. Offer the buckets that are in no group. That list can be empty (every bucket linked, an unlinked savings account holding money): show a text instead, such as linking the account to a bucket;
    - a group's `bucketIds` can hold archived buckets (a past day), which `AddAdjustment` refuses: leave them out of the choice, which may then be empty;
    - with home accounts, `reconciliation.no_accounts` can stand beside accounts (row 21: Unallocated (EUR) 5,00 unlinked, Euro linked to Holiday), where "There is no account in EUR to compare with" is wrong. Word this case (some buckets with money have no account to compare with; set their home accounts) and keep today's text for a currency without accounts;
    - an empty bucket without a home account no longer hides the total (step 21, point 5): check it in the end-to-end run;
    - `ReconcileAdjustment.ChooseBucketHint` ("holds at least") shows whenever nothing is preselected; for an increase it is wrong;
    - decide before the step: the DTO gives no sides, difference or reason for the rest, only its proposal. Either add an additive `rest` to the contract (recommended: the Web does not compute figures) or derive it in the view.
  - *Docs:* the Reconcile section of `docs/GETTING-STARTED.md`.
  - *Error texts (from step 20's review):* `SetBucketHomeAccounts` returns `account.archived` and `account.currency_mismatch`, whose texts in `SharedResource.resx` were written for balances ("The balance must be in the account's currency.", "This account is archived and cannot be changed."). Reword both to fit both uses, keeping `ErrorTextTests` green.
  - DESIGN lines as step 15 wrote them; MudBlazor only, theme tokens only.
- **Scenario variant (rows 19 to 21 run right after row 11):** rows 12 to 18 need stage 2b, so their figures do not apply yet (row 17's 1 000,00 arrives only in step 28). After row 11: Cushion available 10 780,00, Car 2 800,00, Holiday 500,00 EUR, Unallocated (EUR) 5,00; Main 12 580,00 and Cash 1 000,00 (row 8), Euro 505,00, Spare archived.
  - Row 19, without recording balances again: first PLN difference 0,00. Then (Cash *Spending*; Cushion and Car home account Main) group {Cushion, Car / Main}: buckets 13 580,00, accounts 12 580,00, difference -1 000,00, no bucket preselected (two buckets, no Unallocated (PLN)); Cash unbudgeted 1 000,00; row difference -1 000,00, unbudgeted 1 000,00.
  - Row 20: one group {Cushion, Car / Main, Cash} with a spending account: accounts 13 580,00, buckets 13 580,00, difference 0,00, unbudgeted 0,00.
  - Row 21: as in scenario.md (EUR is untouched by rows 12 to 18).
  - Step 33's full run keeps scenario.md's figures.
- **Done when:** scenario rows 19 to 21 pass through the UI on `fintrack_e2e_2_step22` in the variant above; 360 and 1280 px, light and dark.
- **Depends on:** 19 (the Accounts tab as rebuilt there), 21. **Agent:** `frontend-implementer`.
