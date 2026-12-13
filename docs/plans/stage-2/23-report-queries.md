# Step 23. Report queries over time (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/23-report-queries`. (Step 15 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** the data behind every Budget chart (13.1).
- **What we do (tests first):** each query with documented DTOs, from step 6 and step 7, and pinned JSON:
  - `GetNetWorthHistory`: points per currency and converted, gaps with reason and rate date;
  - `GetBucketHistory`: month-end available and net contributed, the month's deposits, spends, transfers in and out, borrowed and repaid;
  - `GetPlanVersusActual`;
  - `GetAllocationShares`: converted amount and share as a decimal fraction; all or nothing on rates.
- **Done when:** scenario rows 12 to 15 hold in handler tests; offline gives gaps, never values.
- **Depends on:** 22 (the Accounts block is complete). **Agent:** `implementer`.
