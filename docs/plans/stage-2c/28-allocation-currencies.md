# Step 28. Allocation across currencies, back end (C)

Status: todo. Branch: `stage-2c/28-allocation-currencies`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E13](decisions.md#e13), [E11](decisions.md#e11) (the rates of a limit).

- **Agent:** `ledger` on Opus
- **Depends on:** 27b
- **Goal:** one payment can settle plans and loans in other currencies and still sums exactly.

## What we do (tests first)

**Slice 1: Domain.**
1. `TargetConversion`: cap (up for a due, down for a room), credit, and the rule that a full cap gives the full due.
2. `AllocationEngine`, `AllocationPlanner`, `RemainderPreselection` and `ProportionalRepayment` stay in the payment's currency; their inputs are converted before, their credits after.

**Slice 2: Application, Api, contracts.**
1. `PreviewAllocation`: the optional `occurredOn` with the caps of that day (E13; `typedRates` and `limitRates` are there since step 27b); the room then uses the rates of that day; `rates` in and out, for credits and dues only; `credit` per line and per loan share, `reason` on a line without a rate, `skipped` in automatic mode.
2. `AllocatePayment`: `credit` per line; the checks of E13.
3. The last three rows of step 24, item 5, go: lines, lenders with loans in several currencies, and buckets with a limit in another currency. `Receivers`, `Plan`, `Prepayable` and `LoansAfter` then take every currency.

**Model test:** allocations with lines in several currencies, manual and automatic, with typed rates and with a missing one. The check of step 24 that no query throws covers all of them.

## Edge cases to test

A yen payment for a plan in EUR; a payment of one minor unit; a due that takes more of the payment through rounding up; a loan that must not be overpaid by a minor unit; a limit in a third currency; two plans in one bucket with different currencies sharing its room; three loans of one lender in two currencies; a tie between buckets in different currencies; a missing rate in both modes, with and without a last known one; **`limitRates` for lines in several currencies:** a lender with only PLN repaid in EUR with a typed conversion rate and no known one, a paying investment bucket, lines of automatic mode, the preselected remainder; **a typed rate far from the provider's, with a limit that binds** (the room does not follow it); a payment that repays a loan in another currency and pays a plan of the same bucket, near its limit; a payment dated before a spend, before a loan was lent and before a lower limit was set.

## Done when

- Property test: the lines sum exactly to the payment, whatever the currencies and rates (invariant 9).
- Property test: no credit is above its due or outstanding principal; a line at its cap settles it completely.
- Property test: what the preview proposes, confirmed at once with the same `occurredOn`, `rates` and `typedRates`, is never refused, and every pair that the write needs was in `limitRates`. The generator types rates up to ten times off, dates payments in the past, and pays from places, limited buckets and investment buckets.
- With one currency the preview's answers are those from before (existing tests, unchanged).
