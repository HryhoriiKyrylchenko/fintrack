# Step 28. Automatic and semi-automatic allocation, back end (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/28-automatic-allocation`. (Step 20 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C15](decisions.md#c15).
- **Goal:** the preview proposes lines from priorities (C15).
- **What we do (tests first):**
  - `AllocationPlanner` (pure); the preview's `mode` and `ask` item; the remainder policy's preselection.
  - Properties: invariant 9 (sum exact, deterministic); a better priority is never served after a worse one; debts before dues at equal priority; a tie the payment cannot cover always asks.
  - Model test: every allocation previewed in both modes.
- **Done when:** scenario rows 17 and 18 in handler tests; `AllocatePayment` unchanged.
- **Depends on:** 12, 27. **Agent:** `ledger`.

## Notes from step 27

- Reading a stored bucket does not check that `priority` is 1 to 99; only the command and the domain do. The planner orders by the value and must not rely on the bounds (for example as an array index).
- `Unallocated` and investment buckets may have a priority; decide here what the planner does with them.
