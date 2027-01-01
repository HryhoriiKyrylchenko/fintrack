# Step 24b. Web: choose the currency of entries, plans and limits; the display currency (C)

Status: todo. Branch: `stage-2c/24b-web-choose-currency`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E7](decisions.md#e7), [E18](decisions.md#e18).

- **Agent:** `frontend-implementer`
- **Depends on:** 24
- **Goal:** the owner uses several currencies in a bucket, and no form takes the currency of an amount from the display currency.

No stored shape and no contract changes. Until this step the screens offer no way to change a display currency, so no form can meet one that differs from the bucket's money.

## What we do (tests first)

**Slice 1: every form gets its currency from the right place.** Start with the list from `git grep -nE "DisplayCurrency|EntryTarget|\.Currency" -- src/Web`, and put it in the Result note.

| Form or view model | Currency of the amount |
|---|---|
| `EntryFormModel`: deposit, spend, opening balance, adjustment | the chosen account's |
| `EntryFormModel`: transfer, move, borrow (amount and fee) | the source account's |
| `EntryFormModel`: repayment | the loan's |
| `AllocationFormModel` (payment and lines) | the payment account's, no longer the source bucket's |
| `AllocationTarget`: plan, loan, lender | the plan's, the loan's, the lender's open loans' |
| `AllocationTarget`: bucket | none of its own: offered for every payment that step 24 accepts |
| `ChangePlanAmountForm`, `WaiveShortfallForm` | the plan's (already so; a test pins it) |
| `RepaymentPlanForm` | the loan's (already so; a test pins it) |
| `CreatePlanForm`, `PlanDialog` | the new currency field |
| `BucketLimitForm`, `BucketLimitDialog`, and the goal in it | the new currency field; the goal has no amount of its own |
| `ReconcileAdjustment` | the account's |

`EntryTarget` loses its currency. Labels such as "Amount (PLN)" follow the table.

**Slice 2: the new fields.**
1. *Limit dialog:* a currency beside the amount. It starts with the currency of the limit in force, else with the display currency. The summary shows old and new, and says when the currency changes: "Limit: 20,000.00 PLN, now 5,000.00 EUR. The currency changes." Changing only the goal sends no limit.
2. *Plan dialog:* a currency beside the amount for a new plan, starting with the display currency. Changing an amount keeps the plan's currency, without a field.
3. *Bucket dialog:* the display currency, changeable at any time, with the sentence "Only the total is shown in it. Plans, limits and entries keep their currency."
4. *Add entry* offers accounts in every currency for deposit, spend, opening balance and adjustment. Two-sided entries still offer only one currency on both sides (until step 25).
5. Texts for `plan.currency_mismatch`, `loan.currency_mismatch` and `bucket.currency_mismatch` say which combination is not possible yet.

## Edge cases to test

**The display currency is changed, then each of these is saved:** a new limit amount, only the goal, a changed plan amount, a waiver, a repayment plan, a limit raise from a deposit. Each keeps the currency of its plan, limit or loan. A limit that was removed: the field starts with the display currency. Changing the currency after typing an amount: "1000.50" in JPY is refused by the form. A lost answer after a changed limit currency, then a retry: the same request. Yen. The German format.

## Done when

- **Browser test:** a bucket with a limit of 20,000.00 PLN gets the display currency EUR; the limit dialog opens with PLN; an amount of 21,000.00 is saved, and the limit is 21,000.00 PLN.
- Browser test: a bucket with PLN and EUR shows both amounts and a total; changing its display currency changes only the total.
- Browser test: allocate a deposit in EUR from `Unallocated` to a bucket whose display currency is PLN.
- `git grep -n "DisplayCurrency" -- src/Web` finds only the bucket dialog and its request, totals, and the starting values of the two currency fields.
- 360 and 1280 px, light and dark.
