# Step 27b. Limits over several currencies, back end: rates loaded, a missing one asked for (C)

Status: todo. Branch: `stage-2c/27b-limits-several-currencies-on`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E11](decisions.md#e11), [E12](decisions.md#e12), [E13](decisions.md#e13) (the room).

- **Agent:** `ledger` on Opus
- **Depends on:** 22, 27
- **Goal:** a bucket with a limit may hold several currencies, and a missing rate stops an entry only when none is known at all.

## What we do (tests first)

**Slice 1: loading and writing.**
1. `LimitRatesLoader`: which days and currencies, one call of `GetKnownRatesAsync`, merged with the typed rates of effective entries by the rule of E11. No call without a limited bucket in several currencies, before or after the command.
2. `LimitRateNeeds`, **the one function** that says which pairs a command needs. The writer, `GetEntryRates` and the preview use it, nothing else decides.
3. `JournalWriter` and the commands that judge months pass the loaded rates. The guard of invariant 6 gets one value for both sides.
4. `typedRates: [{ from, to, rate }]` on every command that can need a rate, `CreatePlan`, `SetBucketLimit` and `AllocatePayment` included. Stored as `rates` only when it is used; left out of the content comparison. Raw-BSON tests with and without it. `limit.rate_needed` (422) after the repeat check.
5. The rows of step 24, item 5, that end with step 27b go. **The three allocation rows stay until step 28:** the preview cannot convert a payment yet. `Receivers` still leaves out a bucket whose limit is in another currency than the payment.

**Slice 2: reading.**
1. Every query that shows a plan, a goal, `limitReached` or a projection passes the loaded rates. New optional fields: the date of today's rate; for a finished month the rate, its date and `preliminary`.
2. `GetEntryRates`, `GET /v1/rates/for-entry?on=&movement=<kind>:<bucketId>:<currency>`, with `movement` repeated. `GetConversionRate` counts typed rates as known ones too.
3. The room in the allocation preview (`Rooms`) is the limit less the value of the whole bucket at the rate of the payment's day. `PreviewAllocation` takes `typedRates` and answers `limitRates` from `LimitRateNeeds` for **all** movements: the owner's lines, the lines of automatic mode, a repayment's lender, a paying investment bucket, and the bucket preselected for the remainder. A named line with `None` answers `limit.rate_needed`; a bucket that no line names is left out of automatic mode and the preselection.

**Model test:** rates that move at random, are missing at times and arrive later; typed ones and empty fields; the clock moves over month ends. The independent model values the bucket itself. The check of step 24 that no query throws now also meets limits in another currency than the bucket's money, for the overview, plans, reports and the preview in all modes.

Until step 29 the screens offer no raise for a bucket with several currencies, because the sum in step 24 would be too low: the refusal is shown, and the owner changes the limit in its dialog.

## Cases that must be tests

- The rule: official, typed on that day, newest stored before it, typed before it, the first one after it; a typed rate of a reversed entry never; a typed one beside an official one is ignored and not stored.
- Several typed rates on one date (the last in replay order counts), a pair typed in the other direction, and a pair whose two currencies were last published on different days.
- A bucket with PLN, EUR and a plan gets its first limit, backdated into a finished month: the month-end rates are loaded and the command is refused.
- 00:30 on 1 May in Warsaw, with rates fetched on the morning of 30 April: April is preliminary, and settles after the UTC day ends.
- An ended plan in a full bucket with two currencies: the bucket can be archived once it is empty.
- No rate anywhere: `limit.rate_needed`, and nothing is written; then the same command with a typed rate; then a second entry without one: accepted, and nothing about rates is stored.
- **A lender that holds only PLN, with a limit in PLN and an open loan in PLN, is repaid in EUR, and no EUR rate is known:** `GetEntryRates` names the pair, and the command without a typed rate is refused. The same for an exchange into EUR, and for a paying investment bucket.
- **Repeats:** after the provider got the rate, with another typed rate, without one, and while the source is down: each writes nothing and succeeds.
- A finished month's official rate arrives: the month is no longer preliminary, and its shortfall appears; no entry was written.
- The same month in the monthly report and on the plan: the same rate and rate date.
- Rates that rise until the bucket is over its limit: no error; a deposit is refused, a spend is not. A repayment in another currency and an exchange in a bucket at its limit: both accepted.
- A payment in PLN allocated to a bucket with a limit in PLN that also holds EUR: the preview's room counts the EUR, and what it proposes is accepted. A payment in EUR into it: still `bucket.currency_mismatch` in the preview and the write, while a deposit in EUR is accepted.
- The rate store is emptied and the source is down: every query answers, the cap is not applied, and the reason is given.

## Done when

- Property test: replaying one journal with any rates gives the same balances, loans and credits.
- **Property test: for random commands, `GetEntryRates` and the preview's `limitRates` name `None` exactly when the write without typed rates is `limit.rate_needed`.**
- A test with a provider that throws: a bucket with one currency, or without a limit, never asks.
- The provider is called at most once per request (counted in a test).
- The pinned JSON changes only by added fields.
