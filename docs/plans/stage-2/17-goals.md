# Step 17. Goals with a date, back end (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/17-goals`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C16](decisions.md#c16).
- **Goal:** limit plus date gives a required monthly amount and a forecast (C16).
- **What we do (tests first):**
  - Bucket `targetMonth` (`MapOptional`, raw-BSON tests, 1b buckets unchanged); `SetBucketGoal`.
  - The forecast and required amount in Domain, with properties: rounding up never leaves the goal short; the forecast agrees with a month-by-month projection through `PlanSchedule`.
  - `goal` on the overview and buckets (additive); model test.
- **Done when:** scenario row 16 in a handler test.
- **Depends on:** 14. **Agent:** `budget-ledger`.
