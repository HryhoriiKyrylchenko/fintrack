# Step 24. Web: charts and category colours (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/24-charts-web`. (Step 16 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C8](decisions.md#c8), [C11](decisions.md#c11).
- **Goal:** four charts that follow DESIGN 12 (C8, C11).
- **What we do:**
  - Spike first: a line with a null gap, a tooltip with the currency in `pl-PL`, palette, legend under the chart on phones. Findings in the Result note; if a requirement fails, stop and ask before any alternative.
  - `CategoryColours` (plain class, tested).
  - Report tabs: net worth (line, period selector), plan versus actual (bars, Y from zero), allocation (donut, at most eight slices with "Other"), bucket history (line, from the bucket's menu). Each has "show as table" and CSV.
- **Done when:** every chart has a table with the same figures; gaps visible; both widths and themes.
- **Depends on:** 23. **Agent:** `frontend-implementer`.
