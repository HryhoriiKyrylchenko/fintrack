# Step 24. Mutation testing and replay timing (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/24-mutation-testing`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** the new rules are tested where it counts; replay and reports are fast enough.
- **What we do:**
  - Stryker on Budget.Domain, Budget.Application, Budget.Infrastructure and Shared.Infrastructure (the FX code), as in 1b step 19; survivors classified and closed.
  - `ReplaySpeedTests` extended: monthly report, net-worth history over five and ten years (FX sets stored beforehand, no network), and one journal page.
  - Threshold as in 1b: a stored projection or snapshot is proposed (not built) only if a warm median at the realistic size exceeds 200 ms.
- **Done when:** recorded in `docs/plans/test-audit.md` ("Phase 2 round") and ARCHITECTURE's rule-6 paragraph.
- **Depends on:** 23. **Agent:** orchestrator (Stryker runs), `test-writer`.
