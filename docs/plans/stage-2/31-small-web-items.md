# Step 31. Small Web items (R)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/31-small-web-items`. (Step 23 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** the 1b leftovers.
- **What we do:**
  - `PlanVersionDto.supersededInSameMonth` (additive, handler test) and its label on the plan page.
  - The Journal's switch uses the server's `types` filter (drops the client-side hiding of definition entries; balances no longer reach the Journal since step 19).
- **Done when:** both screens at both widths and themes.
- **Depends on:** 30. **Agent:** `implementer` (DTO), then `frontend-implementer`.
- **Decided during the step:**
  - *Superseded:* a version is marked when a later one of the same plan, in replay order, starts in the same month (the tie rule of `Plan.AmountIn`). The last one of a month is never marked.
  - *Switch off:* `types` names every entry type except the definitions, `Reversal` (naming it returns every reversal, those of hidden entries too) and `BalanceObserved` (never returned).
  - *One of the filters:* the switch is part of `JournalFilter`, not in the address, like the period. Nothing found shows the "no match" state, and *Clear filters* turns the switch on. The "every entry is hidden" message is removed.
  - *Overlapping loads:* only the newest load changes the page (`JournalFeed`, the load number of the Reconcile page). Older requests are ignored, not cancelled.
- **Result (26 Dec 2026):**
  - **Built:** `PlanVersionDto.supersededInSameMonth` (last, default `false`) and its label on the plan page; the Journal's switch as a server filter; `JournalFeed` for the loaded pages. From the review: a load still running when the Journal is left changes nothing (`LatestLoad`, as on the Reports tabs); before, it could bring the user back from another page when the address named an unknown bucket.
  - **Verified:** Release build with 0 warnings; the full Release suite: total 5137, failed 0, skipped 3 (step 30: 5126).
  - End to end on `fintrack_e2e_31` (dropped; the app was stopped), all passing: the field over HTTP, also after reversing the winning change; the Journal with the switch on and off, with every other filter, paging, reversing and *Clear filters*; overlapping loads with delayed answers (double flips, a flip or a bucket change during *Load more*). Both screens at 360 and 1280 px, light and dark. On phones the label sits 4 px below its own amount and 12 px above the next (it was midway; fixed).
  - Hand mutations: 4 of 5 caught at first (`Skip(index)`; `Reversal` sent; no check for a newer load; the switch left out of `IsActive`). The survivor, `<=` instead of `==` between the months, is now caught by `ALaterChangeForAnEarlierMonth_SupersedesNothing`.
- **Not verified:** CI (runs on the pull request); leaving the Journal during a load in the browser (unit test only). The page's own checks for a newer load and the label have no automated test, only the browser run.
- *Merged as PR #135 (`55e5868`); CI green on the pull request and on `main` (5137 tests, 3 explicit skipped).*
