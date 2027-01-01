# Step 20. Accounts are required; the old model goes; the database is cleared (C)

Status: todo. Branch: `stage-2c/20-accounts-required`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E1](decisions.md#e1) (the checkpoint), [E2](decisions.md#e2), [E3](decisions.md#e3), [E5](decisions.md#e5), [E15](decisions.md#e15).

- **Agent:** `ledger` on Opus (Domain to Api), then `frontend-implementer` (what no longer compiles)
- **Depends on:** 19b
- **Goal:** no entry without an account can be written or read, and nothing of the old model is left.

**This step cannot be undone for a database that is in use.** Before it, entries of stage 2 can be read; after it, not. The pull request's text says in its first line: "Stop the app and clear the database `fintrack` before you start this build." Only the developer does that.

## What we do (tests first)

1. Accounts are required in the entries, the mapping (no longer `MapOptional`), the requests and the validators. The place `null`, "No account" in `AccountSelect` and the row "no account" go.
2. Raw-BSON tests: the new required shapes; an entry without an account is refused on reading.
3. Remove: `SetBucketHomeAccounts` with route, codes, field and tests; `ReconciliationParts`, `groups`, `rest`, the old totals; `reconciliation.no_accounts`; `JournalEntryType.BalanceObserved` in Budget's contracts.
4. The tests on the list of step 19b.
5. Docs: ARCHITECTURE 4.2, 4.8 and 14 as built; `.claude/rules/backend.md`; GETTING-STARTED (accounts before entries, clear the database, old backups need an old build).
6. The stage's cost so far: the table of `token-usage.mjs --stage 2c` goes into `.claude/skills/token-usage/results.md` under a heading for the stage. Until then the costs from step 4 on are only in the local log, which git ignores. Do it before `verify.ps1`, because the file is outside `docs/plans/`. Step 20 itself is not complete in the table: its last session is still open. Decided by the developer, 1 Jan 2027.

## Done when

- `git grep -nE "homeAccount|HomeAccount|ReconciliationParts" -- src tests scripts .github` finds nothing.
- An Api test: a deposit without `accountId` is 400 `validation.failed`.
- `BudgetModelTests` with `CsCheck_Time=20`; the end-to-end suite is green.
- `results.md` holds the stage's cost table, with the steps from 4 to 19b.

## After the merge (the developer)

- Clear `fintrack`, and confirm that the first setup works on it.
- Decide the checkpoint below. Both are recorded by step 21's first commit, not by this step.

## Checkpoint: stop here

Decided by the developer, 1 Jan 2027 ([E1](decisions.md#e1)). After the merge **no agent starts step 21**, also not when `/run-plan-step 21` would be the next number. The orchestrator tells the developer that the stage has reached its checkpoint and what to try:

1. Use the app for some days on the cleared database, with invented data: several buckets in one account, one bucket in several accounts, a move, a reconciliation, an allocation, a reversal.
2. Then decide: go on with steps 21 to 33 as planned, change them (`planner`, mode rescope), or wait.

Step 21's first commit writes the decision with its date into this step's Result note. Step 21 begins only when it says "go on".
