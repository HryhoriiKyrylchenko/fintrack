# Step 32. Mutation testing and replay timing (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/32-mutation-testing`. (Step 24 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** the new rules are tested where it counts; replay and reports are fast enough.
- **What we do:**
  - Stryker on Budget.Domain, Budget.Application, Budget.Infrastructure, Accounts.Domain, Accounts.Application and Shared.Infrastructure (the FX code, including step 31b), as in 1b step 19 (skill `mutation-testing`); survivors classified and closed. The migration tool is left out (one-time, proven by its own run and tests).
  - `ReplaySpeedTests` extended: monthly report, net-worth history over five and ten years (FX sets stored beforehand, no network), one journal page, and reconciliation with home-account groups (both ledgers read).
  - Threshold as in 1b: a stored projection or snapshot is proposed (not built) only if a warm median at the realistic size exceeds 200 ms.
- **Done when:** recorded in `docs/testing/test-audit.md` ("Phase 2 round") and ARCHITECTURE's rule-6 paragraph.
- **Depends on:** 31b. **Agent:** orchestrator (Stryker runs), `test-writer`.
