# Step 22. Database-side journal paging and a type filter (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/22-journal-paging`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C19](decisions.md#c19).
- **Goal:** the Journal reads one page, not the whole journal (C19).
- **What we do (tests first):**
  - `IBudgetStore` paged read; MongoDB range query with every filter (bucket on all its fields, plan and loan with dependents, `types`); the reversal index.
  - Tests: the paged answer equals the in-memory answer of 1b on generated journals (a property against the old handler kept in the test project), owner isolation, the cursor across pages with additions in between.
  - Contract `types` additive.
- **Done when:** the pinned journal JSON unchanged except the new optional filter.
- **Depends on:** 14. **Agent:** `senior-implementer`.
