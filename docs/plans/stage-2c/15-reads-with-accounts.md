# Step 15. Reads with accounts (M)

Status: todo. Branch: `stage-2c/15-reads-with-accounts`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E12](decisions.md#e12) (zero needs no rate), [E15](decisions.md#e15) (preselecting), [E18](decisions.md#e18).

- **Agent:** `backend-implementer`
- **Depends on:** 13, 14
- **Goal:** every screen can show and filter by account before any form asks for one.

## What we do (tests first)

1. `BucketSummaryDto.places` (`accountId`, `amount`; empty places are left out) and `BucketDto.lastAccountId` (the account of the newest effective entry of the bucket; for a two-sided entry the bucket's own side).
2. `GetJournal`: the filter `accountId`, in the database, like the bucket filter (`JournalPageQuery`): it matches either side; a reversal takes the accounts of the entry it cancels. `GET /v1/journal?accountId=`.
3. `GetAccountHoldings` gets a route, `GET /v1/accounts/holdings`, served by Budget, for the Accounts tab.
4. Every field documented; pinned JSON tests changed only by added fields.

## Edge cases to test

An unknown account in the filter: an empty page, as for an unknown bucket today (keep the same rule). The cursor with the new filter over entries of the same moment. A bucket without entries has no `lastAccountId`.

## Done when

- The paging tests of the bucket filter run for the account filter too (same helper), against MongoDB.
- `explain` in an integration test shows that the page uses `replay_order` or a named index, as the bucket filter does.
