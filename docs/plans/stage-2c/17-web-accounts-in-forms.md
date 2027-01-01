# Step 17. Web: accounts in every form that moves money (C)

Status: todo. Branch: `stage-2c/17-web-accounts-in-forms`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E5](decisions.md#e5), [E13](decisions.md#e13) (the source account), [E15](decisions.md#e15) (preselecting), [E18](decisions.md#e18), [E20](decisions.md#e20) (texts).

- **Agent:** `frontend-implementer`
- **Depends on:** 16
- **Goal:** from one merge on, every entry made in the app names its accounts.

**Add entry and Allocate change together.** If only one did, money would arrive in a named account that the other form cannot pay from, or in the place "no account" that *Spend* does not name.

## What we do (tests first)

**Slice 1: Add entry.**
1. Deposit, spend, opening balance, adjustment: one account. Transfer and borrow into a bucket: the source, and "stays in the same account" unless the owner opens "Arrives in another account". Repay: paid from and received in. In this block only accounts in the bucket's currency are offered.
2. The kind `Move between accounts`, with a fee; the address `entries/new?kind=move&bucket=`.
3. Changing the bucket recalculates the choice only if the owner did not make one. A preselected account is visible.
4. The summary and the Journal row name the accounts. Texts for `account.*`, `move.*` and `bucket.insufficient_funds` with the account's name.
5. No account yet: the hint with a link to the Accounts tab instead of the form.

**Slice 2: Allocate and what leads to a form.**
1. The payment's account beside its amount: from outside, where it arrived; from a bucket, the place that pays. *Repay all* (`RepayAllAction`) opens the same form.
2. The adjustment from Reconcile: until step 19 its proposal names no account, so the form preselects or asks.

## Edge cases to test

Exactly one account: no extra click. The account is archived in another tab: the refusal is shown and the list loads again. Money of older entries in "No account": it can be spent, moved into an account and allocated. A decrease from Reconcile that the chosen account cannot cover. Yen. Two quick clicks. A long account name at 360 px.

## Done when

- **Browser test: deposit to `Unallocated` in Bank, then allocate it from `Unallocated` to two buckets.** Then spend from one of them, from Bank.
- Browser test: allocate a payment from outside, then spend it from the same account.
- The suite enters every kind with accounts. A unit test per request type: no form builds one without an account, except from the place "No account".
- With one account, a deposit takes as many inputs as before (counted in the Result note).
- 360 and 1280 px, light and dark.
