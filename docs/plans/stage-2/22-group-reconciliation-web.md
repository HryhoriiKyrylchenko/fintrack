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
  - *Error texts (from step 20's review):* `SetBucketHomeAccounts` returns `account.archived` and `account.currency_mismatch`, whose texts in `SharedResource.resx` were written for balances ("The balance must be in the account's currency.", "This account is archived and cannot be changed."). Reword both to fit both uses, keeping `ErrorTextTests` green.
  - DESIGN lines as step 15 wrote them; MudBlazor only, theme tokens only.
- **Scenario variant (rows 19 to 21 run right after row 11):** rows 12 to 18 need stage 2b, so their figures do not apply yet (row 17's 1 000,00 arrives only in step 28). After row 11: Cushion available 10 780,00, Car 2 800,00, Holiday 500,00 EUR, Unallocated (EUR) 5,00; Main 12 580,00 and Cash 1 000,00 (row 8), Euro 505,00, Spare archived.
  - Row 19, without recording balances again: first PLN difference 0,00. Then (Cash *Spending*; Cushion and Car home account Main) group {Cushion, Car / Main}: buckets 13 580,00, accounts 12 580,00, difference -1 000,00, no bucket preselected (two buckets, no Unallocated (PLN)); Cash unbudgeted 1 000,00; row difference -1 000,00, unbudgeted 1 000,00.
  - Row 20: one group {Cushion, Car / Main, Cash} with a spending account: accounts 13 580,00, buckets 13 580,00, difference 0,00, unbudgeted 0,00.
  - Row 21: as in scenario.md (EUR is untouched by rows 12 to 18).
  - Step 33's full run keeps scenario.md's figures.
- **Done when:** scenario rows 19 to 21 pass through the UI on `fintrack_e2e_2_step22` in the variant above; 360 and 1280 px, light and dark.
- **Depends on:** 19 (the Accounts tab as rebuilt there), 21. **Agent:** `frontend-implementer`.
