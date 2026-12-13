# Step 25. Goals with a date, back end (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/25-goals`. (Step 17 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C16](decisions.md#c16).
- **Goal:** limit plus date gives a required monthly amount and a forecast (C16).
- **What we do (tests first):**
  - Bucket `targetMonth` (`MapOptional`, raw-BSON tests, 1b buckets and 2a buckets with `homeAccountIds` unchanged); `SetBucketGoal`.
  - The forecast and required amount in Domain, with properties: rounding up never leaves the goal short; the forecast agrees with a month-by-month projection through `PlanSchedule`.
  - `goal` on the overview and buckets (additive); model test.
- **Done when:** scenario row 16 in a handler test.
- **Depends on:** 22. **Agent:** `ledger`.
