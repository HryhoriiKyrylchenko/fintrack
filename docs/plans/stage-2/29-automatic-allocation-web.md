# Step 29. Web: priorities and automatic allocation (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/29-automatic-allocation-web`. (Step 21 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C14](decisions.md#c14), [C15](decisions.md#c15).
- **Goal:** the owner can use C14 and C15 in the browser.
- **What we do:**
  - Priority in the bucket dialog; remainder policy in Settings.
  - The allocation page gains *Propose for me*, a proposal built by priority, and the ask step (order the tied targets, preview again).
- **Done when:** scenario rows 17 and 18 through the UI; both widths and themes.
- **Depends on:** 28. **Agent:** `frontend-implementer`.

## Notes from step 27

- `PUT /v1/settings` without `remainderPolicy` means `Ask`. Until this step the form always sends `Ask`. It must load the policy (`SettingsFormModel.FromSettings`), compare it (`ToDto`, `HasChanges`; today a stored policy other than `Ask` enables *Save* without an edit) and send it (`ToRequest`), and `OwnerSettingsState.SaveAsync` must keep it in the settings it builds from the request.

## Notes from step 28

- The contract is ARCHITECTURE 4.7. The Web already sends `mode: "Manual"` and ignores `ask` and `preselected`. A stored policy preselects in `Manual` too. `AllocationPreview.Read` expects one line per line asked, so it must accept the planned lines that follow them in `Automatic`.
- Answering an `ask`: preview again in `Automatic` with fixed lines. Every proposed line keeps its place and amount; the tied targets share only the `remainder`, in the owner's order, each taking the least of its `amount` and what is left of the remainder. It is added to the target's line when it has one (a plan whose shortfall is served), otherwise it is a new line; a target that gets nothing has no line. The lines then sum to the payment, so the preview returns them unchanged, without an `ask` and with nothing left.
- Adding `preselected`: when its target already has a line, add the amount to that line, never a second one (`allocation.duplicate_line`). That includes an `Unallocated` named by currency on the owner's line and by `bucketId` in `preselected`. A loan that is only a share of a `loansOfBucketId` line gets the amount on its own line of `AllocatePayment`, never on the lender line of a new preview: that would split it over all the loans again.
- The 50-line edge: the planner stops at 50, but the answer to an `ask`, a `preselected` target or the shares of a `loansOfBucketId` line can pass 50; the command then refuses and the owner leaves some out.
