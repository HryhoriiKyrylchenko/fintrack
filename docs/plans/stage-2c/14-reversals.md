# Step 14. Reversals: name what blocks them; reverse a whole group (C)

Status: todo. Branch: `stage-2c/14-reversals`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E14](decisions.md#e14).

- **Agent:** `ledger` on Opus
- **Depends on:** 12
- **Goal:** a refused reversal says what to reverse first, and an allocation can be undone in one action.

## What we do (tests first)

1. `BudgetState.FirstOverdraft` also names the entry after which the place is below zero.
2. `JournalWriter`: for a command that writes reversals, `bucket.insufficient_funds` carries `entryId` and `entryType`. Other commands keep today's parameters plus `accountId`.
3. `ReverseGroup` with its validator (at most 100 lines), handler, function and `entry.group_changed` (409). Dependents inside the group do not block; `JournalEntryDependencies` gets the set of entries that are reversed together.
4. The journal's DTO already has `groupId`; the page answers per row whether the group has other effective entries, so that the Web app can offer the action.
5. `BudgetModelTests`: the kind `ReverseGroup`, accepted and refused.

## Edge cases to test

An allocation with a limit raise, this month and in an earlier month (`plan.past_period_changed`). One entry of the group reversed before: the rest is reversed when the lines match, refused when they do not. A closed loan reopens. The money of one line was spent since: nothing is written, the spend is named. A repeat; a second reversal under new IDs (`entry.group_changed`). An archived bucket or account in the group.

## Done when

- Property test: for a random history and a random group, the state after `ReverseGroup` equals the replay without the group's entries.
- Property test: the named entry takes money out of the named place, and after reversing it (and what it names in turn) the first reversal succeeds, for histories where the named entries have no dependents and no archived bucket or account.
