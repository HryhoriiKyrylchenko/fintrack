# Step 19. Web: an account's balance history; the Journal without balances (M)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/19-accounts-history-web`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C22](decisions.md#c22).
- **Goal:** recorded balances are seen and corrected where they belong, on the Accounts tab. The Journal shows Budget entries only.
- **What we do (tests first, `FinTrack.Web.Tests`):**
  - *Accounts tab:* each account opens its balance history (`GET /v1/accounts/{id}/balances`). The history shows date, balance, note and group. A reversed observation is struck through and names its reversal, as the Journal does.
  - *Reverse:* on an active account's effective observation, with the Journal's confirmation dialog and its texts, through `POST /v1/accounts/balances/reversals`. A refusal shows its code's text (`account.archived`, `entry.already_reversed`).
  - *Plain classes:* `AccountsClient` gains the history and the reversal; `BalanceHistoryView` builds the rows.
  - *Journal:*
    - the balance branches of `JournalRow` go, and `MovesNoMoneyType` no longer names `BalanceObserved`;
    - `JournalBalanceRowTests` is deleted, and its cases that still apply move to the history's tests;
    - unused resource texts are removed, with the guard tests updated.
  - *Record balances and Reconcile pages:* unchanged apart from namespaces.
- **Done when:** a balance is recorded, seen in its account's history, reversed there and recorded again; the Journal lists no balance; 360 and 1280 px, light and dark.
- **Depends on:** 17. **Agent:** `frontend-implementer`.
