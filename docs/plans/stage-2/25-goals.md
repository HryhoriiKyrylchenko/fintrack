# Step 25. Goals with a date, back end (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/25-goals`. (Step 17 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C16](decisions.md#c16).
- **Goal:** limit plus date gives a required monthly amount and a forecast (C16).
- **What we do (tests first):**
  - Bucket `targetMonth` (`MapOptional`, raw-BSON tests, 1b buckets and 2a buckets with `homeAccountIds` unchanged); `SetBucketGoal`.
  - The forecast and required amount in Domain, with properties: rounding up never leaves the goal short; the forecast agrees with a month-by-month projection through `PlanSchedule`.
  - `goal` on the overview and buckets (additive); model test.
- **Done when:** scenario row 16 in a handler test.
- **Depends on:** 22. **Agent:** `ledger`.

## Decided with the developer before the step

Interpretations of C16, reported to the developer with the step's plan (none changes the approved shape):

- **Command.** `SetBucketGoal(Id, TargetMonth?)`, `POST /api/v1/buckets/{id}/goal`, body `{ "targetMonth": "yyyy-MM" }`; absent or `null` clears. A document edit under Budget's ledger version, like `SetBucketHomeAccounts`: no entry, no client ID, 204. Failures in this order: `bucket.not_found` (404), `settings.not_found` (404), `bucket.archived` (422); then, only when setting: `goal.month_past` (422, before the owner's current month), `goal.limit_required` (422, no limit in force today). The same month again succeeds and writes nothing (after the checks); clearing an absent goal likewise. Savings and investment buckets may have one; `Unallocated` never has a limit, so it answers `goal.limit_required`.
- **`requiredMonthly`.** remaining = limit in force today - `NetContributed`, never below zero; divided by the months from the current one through the target, both included; rounded up to the minor unit. Zero when the limit is reached (also after the target month). `null` when no limit is in force any more, or when the target month has passed and the limit is not reached.
- **`forecastMonth`.** A projection that assumes the owner pays exactly what the plans ask for: the current month brings `NetContributed` + the `DueNow` of all the bucket's plans; each later month adds each plan's accrual less what its prepayment (`Prepaid`) still settles. The prepayment is already in `NetContributed`, so counting the whole accrual, as C16's text reads literally, would count it twice. The limit cap of a later month uses the projected `NetContributed` at the end of the month before and the limit in force today. The answer is the first month at or above the limit; the current month when it is reached already; `null` without a limit, when the plans never get there, or not within 1,200 months (a bound on the work, so a tiny plan cannot slow the overview).
- **Lifecycle.** Removing the limit, reaching it, archiving and unarchiving all keep `targetMonth`; rename and home accounts keep it too.
- **Contract.** `GoalDto(TargetMonth, RequiredMonthly?, ForecastMonth?)`; `goal` is `null` without a target month. An `init` property, last, on `BucketDto` and `BucketSummaryDto`. `GetBuckets` replays only when a listed bucket has a goal, and without settings no goal can exist.
- **Two slices:** Domain and Application first; then storage, function, pinned JSON and docs.

## Follow-up (not from this step)

- **A payment in the month of a waiver voids the waiver.** Found by slice 1's forecast oracle; behaviour of phase 1b (B11). Example: 500 a month from last month, last month unpaid and waived, 500 due; after paying 500, `DueNow` is still 500, because credit settles the oldest month first and leaves the waiver nothing to cover. The developer decided: fix it on its own branch after step 25 is merged, starting from a compacted or new session. The fix changes a plan rule (ARCHITECTURE 4.5, B11), so it goes to `ledger` with a spec update and a `docs/DECISIONS.md` row. Start with a failing test, check invariant 6 and the backdated-contribution case B11 was written for, then remove the forecast's known limit with waivers (its test is `AWaivedShortfall_StaysWaivedInTheForecast`). **Fixed** on the branch `fix/waiver-after-payment` (24 Dec 2026): a waiver counts only the contributions before it in replay order, and the forecast is exact with waivers (ARCHITECTURE 4.5, `docs/DECISIONS.md`).

## Result (24 Dec 2026)

- **Built:** a bucket's optional `targetMonth`, set and cleared with `SetBucketGoal` (`POST /api/v1/buckets/{id}/goal`), and the computed `goal` (`requiredMonthly`, `forecastMonth`) on the bucket list and the overview. The arithmetic is in `Goal.cs`, the projection in `PlanSchedule.FirstMonthReaching`; the limit cap's rule moved to one private method (`Fit`) with unchanged results. ARCHITECTURE 4.1 and 4.6, `docs/DECISIONS.md` and the note under C16 are updated.
- **Decisions taken during the step** (each accepted by the reviewer):
  - The forecast keeps a waiver in effect today, so with waivers the month is approximate until the follow-up fix. `AWaivedShortfall_StaysWaivedInTheForecast` pins it, and the oracle property runs without waivers. (Until the follow-up fix; it replaced that test and added waivers to the property.)
  - The bound covers the months M+1 to M+1200.
  - No validator: the body has no shape rule beyond the month's format, which the JSON reader checks.
  - An archived bucket listed with `includeArchived` shows its goal with computed figures.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 4730, failed 0, skipped 3 (step 24: 4650).
  - End to end through the Api on a throwaway database (dropped), 87 checks: scenario row 16 (200.00 a month, forecast M+4) on the bucket list and the overview, every failure code and the month-before-limit order, clearing, a prepayment, a limit removed later, rename, archive and unarchive, the same figures after a restart, the stored document, no journal entry written. Only the Car part of the scenario was seeded. Run before the review fixes, which changed no logic.
  - Hand mutations, all caught: the prepayment not subtracted; the months without the current one; rounding down; the month and limit checks swapped; `Rename` dropping the target month.
- **Review:** approved, no critical or major finding. Fixed: the spec and `BucketDto` still said the bucket list holds definitions only; an archived bucket's figures were not pinned; remarks on `GoalDto`, `Bucket` and `PlanSchedule`; a test that the bucket list replays only for a goal.
- **Left open (nit):** rounding up is tested only with two decimal places, the only scale today's currencies have; another scale can be defined only in the kernel's own tests.
- **Not verified:** CI (runs on the pull request).
- *Merged as PR #117 (`67ae57b`); CI green on the pull request and on `main` (4730 tests, 3 explicit skipped).*
