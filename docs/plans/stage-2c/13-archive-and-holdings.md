# Step 13. Archiving an account asks the buckets; the race is shown (C)

Status: todo. Branch: `stage-2c/13-archive-and-holdings`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E6](decisions.md#e6).

- **Agent:** `ledger` on Opus
- **Depends on:** 12
- **Goal:** an account with bucket money cannot be archived, and if two writes cross, the app says so and can repair it.

## What we do (tests first)

1. `GetAccountHoldings` in `Budget.Contracts`, from the replayed places of today; every kind of bucket; a place below zero of an investment bucket counts too. Its handler must not ask Accounts (test: no such message is sent).
2. `ArchiveAccount` asks it after its own balance check: `account.holds_bucket_money` (422) in `AccountsErrorCodes`, with a resource text that says to move the money first.
3. `GetBudgetOverview`: an attention item `ArchivedAccountHoldsMoney` with the account and the buckets. The Web app shows it with a link to the Accounts tab, where archived accounts can be unarchived.
4. `AccountsModelTests`: the fake of Budget's answer holds money at random; archive is accepted and refused for this reason.
5. The account's rows in `ARCHITECTURE` 14.2 as built.

## Edge cases to test

- **The race:** a hook in the fake Budget ledger archives the account between the directory read and the commit. The entry is stored, the overview shows the item, unarchiving removes it, and a move out then works.
- The other order: the entry is committed first, then archiving is refused.
- Budget cannot be read (conflict): archiving fails with `concurrency.conflict` and writes nothing.
- Holdings that cancel out over buckets (+100 and -100 in one account) still refuse.

## Done when

- The race test above passes in `FinTrack.Api.IntegrationTests` with both real ledgers, and in the Application tests with fakes.
- A browser look: the refusal's text on the archive dialog, at 360 px.
