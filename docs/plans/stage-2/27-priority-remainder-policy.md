# Step 27. `Priority` and `RemainderPolicy`, back end (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/27-priority-remainder-policy`. (Step 19 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C14](decisions.md#c14).
- **Goal:** the inputs of automatic allocation (C14).
- **What we do (tests first):**
  - Bucket `priority` and `SetBucketPriority`.
  - The settings field and the additive `PUT` property.
  - Raw-BSON and 1b-documents tests; model test.
- **Done when:** saving unchanged settings still writes nothing; a missing field reads as `Ask`.
- **Depends on:** 22. **Agent:** `ledger`.
