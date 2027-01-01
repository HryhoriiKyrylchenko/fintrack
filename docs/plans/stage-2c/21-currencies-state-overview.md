# Step 21. State and overview per currency (C)

Status: todo. Branch: `stage-2c/21-currencies-state-overview`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E4](decisions.md#e4), [E7](decisions.md#e7), [E12](decisions.md#e12).

- **Agent:** `ledger` on Opus
- **Depends on:** 20
- **Goal:** the state and the first readers can handle a bucket with several currencies, while the commands still allow only one.

**Before you start:** the developer must have decided to go on ([E1](decisions.md#e1)) and have cleared `fintrack`. This step's first commit records both in step 20's Result note, together with its merge note. If the developer has not stated them, stop and ask.

## What we do (tests first)

**Slice 1: Domain.** `BucketBalance` holds its figures per currency (`NetContributed`, `OutstandingPrincipal`, `Available`, deposited, adjusted). `Loan` keeps its own currency. Archiving, the plan cap and the limit read the figures of the one currency that is possible today; where several would need a rate, they throw until step 27 passes rates to them, and the commands keep that state unreachable. Property tests build such states directly in Domain.

**Slice 2: Application and contracts, additive.**
1. `BucketSummaryDto`: `dues`, one element per currency of the bucket's plans (`currency`, `due`, `shortfall`; empty without a plan). `Summary` no longer starts from the bucket's currency for it. The old `DueByPlans` and `Shortfall` stay until step 24.
2. `BucketSummaryDto`: `amounts` (per currency: available, net contributed, outstanding) and `total` (amount in the bucket's currency, rate date, or the reason). The old single figures stay until step 24.
3. A shared `Valuation` for current totals: converts each currency once with `GetRateAsync`, all or nothing, and **a zero amount needs no rate**. Overview, bucket totals and allocation shares use it.
4. `GetBuckets`, attention items and the goal read the new figures. `LimitReachedSince`, the goal and the room of a limit take their currency from the limit, a due from the plan, and never from the bucket.

## Edge cases to test

A currency with a zero sum and no rate: the total is there. One currency without a rate: only the figures that need it are missing. A bucket with money lent out in one currency and money in another. JPY beside PLN. An investment bucket below zero in one currency.

## Done when

- Property test: per bucket and currency `Available = NetContributed - OutstandingPrincipal`, and the sum of the places in that currency.
- The overview and the allocation report give the same total, or both none, for random holdings and random missing rates.
- Every figure of stage 2 is unchanged for a bucket with one currency (existing tests, unchanged).
