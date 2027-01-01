# Step 19. Web: Reconcile per account, Accounts tab, first setup (C)

Status: todo. Branch: `stage-2c/19-web-reconcile-accounts`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E15](decisions.md#e15), [E18](decisions.md#e18).

- **Agent:** `frontend-implementer`
- **Depends on:** 17b, 18
- **Goal:** the owner sees where each bucket's money is, compares each account, and is led through the first setup.

## What we do (tests first)

1. `ReconcilePage` on the new rows: per account the recorded balance, what the buckets have, the difference or its reason, and *Record balance* or *Adjust*. The adjustment opens with bucket, account, amount and direction filled in and comes back.
2. Accounts tab: under each account **all** buckets with money there, each with its amount, and their sum. Archiving explains `account.holds_bucket_money` with a link to *Move between accounts*.
3. Bucket card and list: the amounts per account on expanding.
4. The home accounts dialog and its links go from the screens. The command still exists until step 20.
5. The first setup on the overview (E18): `SetupChecklist` (plain class) from settings, accounts, buckets and entries; it disappears with the first entry.
6. The attention item of step 13 as a full row.

## Edge cases to test

No account; one account without a balance; ten accounts; an investment bucket; a spending account with a surplus; the entry's setup order when buckets exist but no account; a direct link to the Accounts tab.

## Done when

- Browser test: from an empty database through settings, account, bucket and opening balance, only by following the checklist.
- Browser test: one account with three buckets and one bucket in two accounts: the Accounts tab, the bucket's card and Reconcile show the same amounts.
- Browser test: a difference of 25.00 in one account is adjusted, and the row then shows no difference.
- `git grep -n "HomeAccounts" src/Web` finds nothing.
- 360 and 1280 px, light and dark.
