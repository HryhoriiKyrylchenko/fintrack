# Step 28. Automatic and semi-automatic allocation, back end (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/28-automatic-allocation`. (Step 20 before the 13 Dec 2026 revision.)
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

## Decided with the developer before the step

Interpretations of C14 and C15, reported to the developer with the step's plan (none changes stored data or `AllocatePayment`):

- **Order of work.** The owner's fixed lines are filled first, by the engine as today. The planner then splits what is left of the payment and of the rooms. Its lines come after the fixed ones, and the engine runs over all of them, so invariant 9 keeps its existing proof.
- **What is planned.** Active buckets with a priority, in the payment's currency; plans and open loans whose target is not the source (a plan into the source, a loan lent by the source). `Unallocated` and investment buckets get no special case: they take part through the plans they have (none for `Unallocated`) and never lend.
- **Stages.** Per priority, best first: the plans' shortfalls (oldest unsettled month first), the open loans (oldest first), the current dues (`DueNow` minus `Shortfall`). A demand is capped by its bucket's room left; a loan uses no room. Priorities are ordered by value only (a stored value is not bounded).
- **One line per target.** A plan with a shortfall and a due gets one line, at the place of its first part. A planned line asks exactly what it gets, so it has no `cappedBy`.
- **A target the owner fixed is the owner's:** the planner never adds to it (a `loansOfBucketId` line fixes every open loan of the lender). A fixed one-time deposit into a bucket fixes only that deposit and uses its room.
- **Ties.** When the demands left at one stage come from two or more buckets and sum to more than what is left, and something is left, the preview asks and the planner stops: nothing at that stage and nothing after it, so a worse priority is never served first. With nothing left there is nothing to ask. Within one bucket there is no tie: oldest first.
- **The answer to an ask** is fixed lines (revised during the step): every proposed line keeps its place and amount, and the tied targets share only the `remainder`, in the owner's order. Each takes the least of its `amount` and what is left of the remainder: added to its line when the target has one (a plan whose shortfall is served), otherwise as a new line; a target that gets nothing has no line. The lines then sum to the payment, so the next preview gives them back unchanged and does not ask again. *Rejected:* moving a tied plan's whole line to its place in the owner's order (the first version): a due of another bucket could then take money from a shortfall already served.
- **At most 50 lines** (`MaxLines`, the command's limit): the planner stops when the fixed and planned lines reach it; the rest stays in the remainder.
- **Contract (additive).** `PreviewAllocation.mode` (`Manual` by default, `Automatic`), last. `lines` may be empty only in `Automatic`. `AllocationPreviewDto` gains, last, `ask` (`priority`, `stage`: `Shortfall`, `Loan`, `Due`; `targets`: `planId` or `loanId`, `bucketId`, `amount` still due at that stage) and `preselected` (`planId`, `loanId` or `bucketId`, and `amount`); each `null` when there is none.
- **`preselected`, in both modes** (C14: "in a preview"), when something remains and nothing is asked. It never changes `lines` or `remainder`. A target that already has a line means: add the amount to that line.
  - `ExtraDeposit`: the bucket with the best priority and room left; the amount is capped by that room.
  - `RepayLoan`: the oldest loan still open after the lines, with or without a priority; capped by what is left of it.
  - `Prepay`: the plan of the bucket with the best priority, room left and a plan that still accrues after this month; the oldest such plan of that bucket; capped by the room.
  - Two buckets sharing the best priority: nothing is preselected, never an arbitrary choice.
- **Two slices:** (1) planner, contract, handler, unit, property and model tests; (2) function and JSON tests, the Web's contract tests, docs.

## Decided during the step (refines the decided block)

- An ask target's `amount` is already capped by its bucket's room.
- An `Unallocated` bucket is preselected by its `bucketId`. When the owner already has a line to it by currency (`unallocated`), the amount is added to that line: both together are `allocation.duplicate_line`.
- **50 lines.** The limit counts lines, not money. The planner stops at 50 without asking, also inside a stage the money covers. The answer to an `ask`, a `preselected` target or the shares of a `loansOfBucketId` line can still pass 50; the command then refuses (`TooManyLines`) and the owner leaves some out. No special case for so many targets.
- **`Prepay`.** "Still accrues after this month" is read before the limit cap: a plan paused until further notice does not count, one that has not started does. The amount is also capped by what a plan with a known end can still settle through that end after the lines (`PlanSchedule.LeftToSettle`; agreed with the developer, 24 Dec 2026), and a plan already paid through its end is passed over. Without a known end only the room caps it; that includes a plan with an end whose later shift pause has no last month.
- **Archived lenders** cannot have an open loan (`bucket.has_open_loan`), so no loan is missed by planning only for active buckets.
- The oldest unsettled month moved from the attention list to `PlanStanding.ShortfallSince`, shared by both.

## Result (25 Dec 2026)

- **Built:** `AllocationPlanner`, `RemainderPreselection`, `PlanStanding.ShortfallSince`, `PlanSchedule.AccruesAfter` and `LeftToSettle` (Domain); `mode`, `ask` and `preselected` on the preview (Contracts); its validator and handler (Application). `AllocatePayment` is unchanged. No source change in `src/Web` or `src/Api`; the Web's preview request now carries `"mode":"Manual"`. ARCHITECTURE 4.1 and 4.7, `docs/DECISIONS.md`, the endpoint table and step 29's notes are updated.
- **Settled during the step:** the block "Decided during the step", and how an `ask` is answered (revised in the first block). The reviewer accepted each.
- **Found in review:** approved with nits, no critical or major finding. Fixed:
  - `LeftToSettle` had no fixed example with a waiver or the limit cap, and none for a plan that has not started.
  - The second model test counted cases over random histories, the pattern given up on 24 Dec 2026; fixed previews now prove each case, and the random histories only check the answers.
  - Where the amount goes when the preselected loan is a share of a `loansOfBucketId` line was ambiguous (contract, ARCHITECTURE 4.7, step 29).
  - Six comments tied priorities and the policy to the automatic mode only; the figures for `Prepay` were computed for every policy.
  - Accepted as it is: a plan with an end and a later open-ended shift pause has no known end, so only the room caps its prepayment.
- **Verified:**
  - Release and Debug builds with 0 warnings; the full Release suite: total 4949, failed 0, skipped 3 (step 27: 4884). The four model tests with `CsCheck_Time=20`.
  - End to end through the Api on `fintrack_e2e_28` (dropped; the app was stopped), 89 checks, all passing: rows 17 (confirmed: three entries in one group) and 18, a tie answered in both orders, semi-automatic, each policy in both modes, the `Prepay` cap, the default mode, and no write by any preview.
  - Hand mutations, all caught: a tie within one bucket; loans after dues; the room not reduced between stages; a planned line for a plan and for a loan the owner fixed; `preselected` beside an `ask`; waivers left out of `LeftToSettle`; the plan's own line not subtracted.
  - Sonar: no findings in the changed files; the last three, two of them older than this step, were fixed in the tests after the other checks, and the build, the full suite and Sonar were run again.
- **Not verified:** the fixes after the review were not reviewed again; CI (runs on the pull request).
- *Merged as PR #126 (`5b6a5a6`); CI green on the pull request and on `main` (4949 tests, 3 explicit skipped).*
