# Step 17b. Web: Journal by account; reverse a whole allocation (M)

Status: todo. Branch: `stage-2c/17b-web-journal-reversal`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E14](decisions.md#e14), [E18](decisions.md#e18).

- **Agent:** `frontend-implementer`
- **Depends on:** 17
- **Goal:** an allocation can be undone from the Journal, and a refusal says what to reverse first.

## What we do (tests first)

1. The Journal's account filter in the address (`account=`), beside the bucket filter; it survives a reload.
2. *Reverse whole allocation* on a row whose group has other effective entries, with a dialog that lists every entry it reverses. For a deposit with a raise: "Reverse the deposit and the raise".
3. A refused reversal says "Reverse this first: Spend of 12 Jan 2026" with a link that opens the Journal at that entry's bucket and account; the sentence comes from `entryType` and `date`.
4. `entry.group_changed`: the page loads again and says why.

## Edge cases to test

A group with one entry left. A raise of an earlier month (`plan.past_period_changed`). An allocation of 50 lines in the dialog at 360 px. A lost answer, then the same click again: one group of reversals.

## Done when

- Browser tests: reverse a whole allocation, and the overview shows the figures from before; a refused reversal names the spend. A test for the text when the named entry cannot be reversed either (a borrow with repayments, an archived account).
- 360 and 1280 px, light and dark.
