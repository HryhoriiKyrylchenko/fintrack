# Step 18. Reconciliation per account, back end (M)

Status: todo. Branch: `stage-2c/18-reconciliation-accounts`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E15](decisions.md#e15), [E16](decisions.md#e16).

- **Agent:** `backend-implementer`
- **Depends on:** 15
- **Goal:** the answer compares each account with what the buckets should have there.

## What we do (tests first)

1. `ReconciliationDto` gains, per currency, `accounts` (the rows of E15) and `accountTotals`. The old fields (`groups`, `rest`, `unbudgeted`, `proposedAdjustment`) stay unchanged until step 20.
2. A pure function `AccountReconciliation` in `Budget.Application`: places on the day, balances on the day, purposes, statuses; out come the rows and the proposals.
3. Entries without an account (possible until step 20) are a row of their own, "no account", with a difference only as information.
4. The day: `BudgetSnapshot.StateOn(asOf)`, as today.

## Edge cases to test

No balance recorded; a balance on another day than asked; an archived account with money on a past day; a spending account above and below; **three buckets in one account (savings, `Unallocated`, investment), and one of them in two accounts:** each row lists its buckets with their amounts; an investment bucket at the bank and one below zero; a decrease that `Unallocated` cannot cover; JPY; a purchase between the two reads of the ledgers (the next read is right).

## Done when

- Property test: the sum of `held` over a currency's rows equals the sum of `Available` over its buckets, investment buckets included.
- Property test: after writing the proposed adjustment, the row's difference is zero.
- The pinned JSON changes only by added fields.
