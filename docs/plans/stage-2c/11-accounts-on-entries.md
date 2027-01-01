# Step 11. Accounts on entries, back end: single entries and transfers (C)

Status: todo. Branch: `stage-2c/11-accounts-on-entries`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E4](decisions.md#e4), [E5](decisions.md#e5), [E6](decisions.md#e6) (reading and checks); context: [E1](decisions.md#e1).

- **Agent:** `ledger` on Opus
- **Depends on:** 10b
- **Goal:** opening balances, deposits, spends, adjustments and transfers can name their accounts, and the state knows what each bucket holds where. The account is optional until step 20.

## What we do (tests first)

**Slice 1: Domain and Application.**
1. A typed `AccountId` in `Budget.Domain` (the existing home account IDs use it too).
2. The entry types gain optional accounts; the content comparison for repeats includes them.
3. `BudgetState`: places per bucket, `null` as a place of its own. `Available` is the sum of places; `NetContributed` and `OutstandingPrincipal` are tracked apart. `FirstOverdraft` looks at places and names the account. Two currencies in one account throw (invariant 14).
4. A borrow and a repayment move money in the place `null` until step 12.
5. `GetAccountDirectory` in `Accounts.Contracts` with its handler (no replay, no settings).
6. `JournalWriter` reads it after the state, and `JournalWriteContext` checks accounts after the repeat check. `account.*` codes exist in `BudgetErrorCodes`.
7. `bucket.opening_balance_exists` is per place. `ArchiveBucket` requires every place to be zero.
8. `ReverseEntry` refuses with `account.archived`.

**Slice 2: storage, Api, contracts.** Optional elements `accountId`, `fromAccountId`, `toAccountId` with raw-BSON tests, with and without; an entry of stage 2 still reads. Requests gain optional properties, last. The journal's DTO fills `accountId` and gains `toAccountId`.

**Model test:** `BudgetModelTests` gets two to three accounts per currency, one of them archived at times, and names them at random or not at all. Its own simple model keeps places, and compares them after every step.

## Edge cases to test

**One account with three buckets, one bucket in three accounts:** a spend of one bucket never uses another bucket's money in the same account, and never its own money in another account. A spend above what the account holds while the bucket has enough elsewhere: refused, with `accountId`. A backdated spend before the account's money arrived: refused, with the first day. A repeat after the account was archived: succeeds, writes nothing. JPY. A transfer within one account between two buckets. An investment bucket below zero in a place: allowed.

## Done when

- Property tests: places of a savings bucket never below zero at any point; the sum of places equals `NetContributed - OutstandingPrincipal`; a bucket's figures do not depend on which accounts its entries name.
- All tests of stage 2 that name no account pass unchanged.
- The Web app works unchanged against this build (end-to-end suite green).
