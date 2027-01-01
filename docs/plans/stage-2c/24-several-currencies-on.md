# Step 24. A bucket holds several currencies; one `Unallocated`; the database is cleared (C)

Status: todo. Branch: `stage-2c/24-several-currencies-on`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E2](decisions.md#e2), [E3](decisions.md#e3), [E7](decisions.md#e7).

- **Agent:** `ledger` on Opus, then `frontend-implementer` (`Unallocated`, loans, and what no longer compiles)
- **Depends on:** 23
- **Goal:** in the back end the account alone decides the currency of an entry. The screens offer it in step 24b.

**The two slices are reviewed apart:** `code-reviewer` sees slice 1 before slice 2 begins, and the whole change at the end, which is what the gate needs.

**This step cannot be undone for a database that is in use.** The pull request's first line tells the developer to stop the app and clear `fintrack` before starting this build.

## What we do (tests first)

**Slice 1: back end.**
1. `Bucket.currency` becomes `displayCurrency`; `SetBucketDisplayCurrency`.
2. One `Unallocated` per owner: the unique index, the request members `unallocated`, `fromUnallocated`, `toUnallocated` as flags, on demand with the reporting currency.
3. Entries are no longer held to the bucket's currency. A `Move` and a borrow may convert.
4. **The display currency decides nothing but the total.** Every other use of the bucket's currency goes: `RaiseLimit`, `AllocationRules`, the allocation preview (item 6), the reports, `BudgetState`. List each use before starting (`git grep`).
5. **Closed until their step,** each with a test that it is refused:

   | Refused | Code | Until |
   |---|---|---|
   | a contribution whose arriving currency is not the plan's | `plan.currency_mismatch` | 26 |
   | a repayment in another currency than the loan's | `loan.currency_mismatch` | 26 |
   | a plan in another currency than the bucket's other plans, ended ones included | `plan.currency_mismatch` | 26; with a limit on the bucket 27b |
   | a plan in another currency than the bucket's limit | `plan.currency_mismatch` | 27b |
   | a limit in another currency than the bucket's money entries, plans or earlier limits | `bucket.currency_mismatch` | 27b |
   | money in another currency than the limit's into, or out of, a bucket that has or had a limit | `bucket.currency_mismatch` | 27b |
   | an allocation line whose plan or loan is in another currency than the payment | `bucket.currency_mismatch` | 28 |
   | a `loansOfBucketId` line whose lender has an open loan in another currency than the payment | `bucket.currency_mismatch` | 28 |
   | a plan or bucket line into a bucket whose limit, in force today or on the payment's date, is in another currency than the payment | `bucket.currency_mismatch` | 28 |

6. **The allocation preview never adds or compares two currencies.** The checks of the last three rows, and the one on money into a bucket that has or had a limit, are in `AllocationRules`, so the preview and the write share them. In `PreviewAllocationHandler`:
   - `Receivers` no longer looks at the bucket's currency. It leaves out every bucket into which the write would refuse the payment's currency (the rows on limits), so automatic mode, `Rooms` and the remainder's preselection never name one.
   - `Plan`, `Prepayable` and `LoansAfter` take only plans and loans in the payment's currency.
   - A loan line is not touched by the lender's limit, as today.
7. Remove the old single figures from the contracts, `DueByPlans` and `Shortfall` included.
8. New raw-BSON shapes for the bucket. The exception of E2 ends here.

**Slice 2: Web, only what must change with the contracts.**
1. The renamed members. No screen changes a display currency yet, so a bucket made in the app still has one currency.
2. `Unallocated` is one bucket: forms and lists offer it once per currency that it holds (`amounts`) or that a payment has, and send the flag. Money in EUR that arrives there can be allocated from there.
3. `RepayAllAction.For` groups by lender **and** currency, so it never adds two currencies; the address gains the currency. A lender with open loans in several currencies gets no button until step 30: the Api would refuse the line. Look for every other sum over loans, plans or buckets in `src/Web`.
4. `LimitRaiseOffer` and `AllocationRaiseOffer` read the amount in the limit's currency from `amounts`, and give no offer when the bucket holds another currency too (possible from step 27b on; then steps 29 and 30).

**Model test:** accounts in PLN, EUR and JPY; every command in random currencies; `SetBucketDisplayCurrency` as a kind.

## Edge cases to test

**One open loan in PLN and one in EUR from one lender** (`Unallocated` can have that): the Loans page and the preview answer, a `loansOfBucketId` line is refused, single loan lines are accepted in their currency. **A payment in EUR and a bucket with a limit in PLN and a priority:** named in a line it is refused by preview and write; automatic mode and the preselection leave it out. **A changed display currency on a bucket with a plan, a limit and a goal:** the overview, `GetBuckets`, `GetPlans`, plan versus actual, bucket history, reconciliation and the allocation preview (manual and automatic) answer (Api tests), with the figures from before except the total. Changing the display currency changes no amount and no plan. Two first commands at once create one `Unallocated`. Archiving a bucket with zero PLN and 1 JPY is refused. A repeat of `CreateBucket` after the display currency was changed is `bucket.id_reused`, as after a rename.

## Done when

- `git grep -n "CheckBucket"` shows no currency check outside item 5, and `DisplayCurrency` is read only by totals, mappings and its own command.
- The model test changes display currencies at random and calls every query of the overview, plans, loans, reports and the preview (manual, automatic, `loansOfBucketId`, payments in every currency) after each step: none throws. This check stays in the model test; steps 26 to 28 widen it.
- Property test: the lines and the preselected remainder that the preview proposes for a payment dated today are accepted by the write.
- Browser test: deposit EUR and PLN to `Unallocated`, then allocate each to a bucket of its currency.
- `git grep` shows no way in `src/Web` to change a display currency (step 24b adds it).
- ARCHITECTURE 3, 4.1, 4.2 and CLAUDE.md ("Each bucket has its own currency") as built.

## After the merge (the developer)

Clear `fintrack`. The next step's first commit records it in this step's Result note.
