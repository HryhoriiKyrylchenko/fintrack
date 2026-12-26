# Step 29. Web: priorities and automatic allocation (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/29-automatic-allocation-web`. (Step 21 before the 13 Dec 2026 revision.)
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

## Decided before the step

Interpretations of C14 and C15, reported to the developer with the step's plan (no stored data, contract or `src/Api` change):

- **Priority** is edited in the bucket dialog, which becomes *Edit* as the account dialog did in step 20 and 22: optional, a whole number 1 to 99, empty clears it. Rename and priority are two requests, only the changed one is sent; when the first is saved and the second refused, the dialog stays open and says so (the pattern of `AccountFormModel.SaveAsync`). A new bucket may get one too (create, then priority). `Unallocated` has the dialog with the priority only (it cannot be renamed). The Buckets screen shows a set priority.
- **Remainder policy** is a choice in Settings, *When money is left over*, not on the first-run screen (where `Ask` is sent).
- **Two buttons on the form:** *Preview* (`Manual`, as today) and *Propose for me* (`Automatic`). For *Propose for me* wholly empty lines are ignored, so no line is needed; a half-filled line is still an error. *Preview again* repeats the mode last used.
- **Planned lines** follow the owner's in the proposal, marked *By priority* (icon and text), with no "asked" amount because the owner asked nothing. Each has an entry ID made once per form and target, renewed by the next allocation, so a double submit writes once. A planned, tied or preselected target that is not among the loaded ones means the figures changed: read again and ask again, as for an unknown loan share.
- **Nothing planned** (no priority, or nothing due) is explained in words; the remainder can still be placed.
- **The ask** is a list of the tied targets with what each wants, put in order with *Move up* and *Move down* buttons (no drag). While it is open there is no remainder choice and no *Continue*; *Use this order* or *Back*. The answer keeps every row as shown (what was asked, its cap, "Not sent") and adds the shares by the contract's rule. It is sent in `Automatic` as exactly the lines that would be written (a lender line as its loans' shares) and must come back unchanged, without an `ask` and with the same remainder; otherwise the figures changed.
- **The preselection** is a ticked choice above the remainder's list, naming the target, the amount and the setting it comes from. What it does not cover still needs the owner's choice in the list; unticked, the whole remainder does. The list never offers the ticked target. *Rejected:* a preselected radio, because the amount can be less than the remainder.
- **Where the preselected amount goes:** added to the line of its target when it has one (also `Unallocated` named by its ID, and a loan that is a share of a lender line: to that loan's own line), otherwise a new line before the remainder's. The final check allows a plan line with it to be capped by what the plan asks now (a prepayment, explained in the summary as today); any other cap on it means the figures changed.
- **Two slices:** (1) the plain classes with their tests: clients, bucket and settings form models, `OwnerSettingsState`, the allocation form model, preview, ask, preselection, final allocation and check, summary; (2) the pages, dialogs, texts, styles and docs (DESIGN 8 and 9).

## Decided during the step (refines the decided block)

- **Figures changed** (a target in the answer is not loaded): buckets, overview, plans and loans are read again, not only plans and loans, so a bucket created elsewhere does not repeat the notice.
- **Room under a limit in the final check.** A plan line that prepays is capped there at its due, so it uses less room than the command writes. A remainder line to the same bucket can then pass the check and be refused with `bucket.limit_exceeded`; the existing refusal explains it and offers the raise. The Web app does not compute rooms.
- **The final check** also demands that what the answer leaves over is exactly what the allowed caps cut.
- **A line proposed at zero that gets the preselected amount** is sent, so it is not also listed as "Not sent".
- **A new bucket whose priority was refused** exists: the dialog continues as an edit, and only the priority is sent again.
- **After "figures changed"** the primary button repeats the last mode and the other button offers the other one. "Nothing was added by priority" shows only when money is left. The preselection names the setting, not its value.
- **The remainder's choices** come from the draft that was previewed, not from the form, which can change while the preview is on its way.
- **DESIGN 10 on phones:** the buttons of `.fintrack-form-actions` (which now wraps) and `.fintrack-review-actions` are at least 44 px high on every form (they were 37 px); the ask step's move buttons have a visible focus ring.
- **A priority that failed after the name** "could not be confirmed" (the answer may be lost after the write). The dialog keeps its title; the next save clears the message first.

## Result (25 Dec 2026)

- **Built:** `AllocationAsk` and `AllocationAskStep`; the automatic mode, planned lines, preselection and final check in `AllocationFormModel`, `AllocationPreview`, `AllocationConfirmation` and `AllocatePage`; the priority in `BucketDialog`, `BucketFormModel`, `BucketsClient` and `BucketsPage`; the remainder policy in `SettingsForm`, `SettingsFormModel` and `OwnerSettingsState`; texts, `app.css`, DESIGN and GETTING-STARTED. No change in `src/Api` or `src/Budget`.
- **Found in the verification run:** the button height and the focus ring (above).
- **Found in review:** approved, no critical or major finding. Fixed:
  - The dialog said that the priority was not saved when that was not known, and kept saying so when the next save failed on the name.
  - No Web test had a tie of loans.
  - The remainder's choices read the live form; the "too many lines" advice did not fit the new cases; an odd line in a property test; GETTING-STARTED overstated the preselection.
  - Accepted as it is: with 50 lines of the owner's and money left, the page says that nothing was added by priority, though the limit is the reason. Likewise, when the planner itself stops at 50 lines, the page names the limit only once a choice would pass it.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 5052, failed 0, skipped 3 (step 28: 4949).
  - End to end through the UI on `fintrack_e2e_29` (dropped; the app was stopped): rows 17 (confirmed: three entries in one group) and 18; ties with and without an existing line; each policy; preselections below the remainder and on a lender line's share; `Unallocated`'s priority; a refused priority; a double click; keyboard focus; both widths and themes. 183 checks: 2 failures were the button height, 1 was a wrong expectation in the script. After the fixes, 32 checks, all passing, with a tie of loans.
  - A last run of 61 checks (one wrong expectation in the script, no defect): the 50-line limit (planned lines, a preselection, a tie's answer, 50 lines written with the rest left in the source); a limit raise with a preselection, also in the same bucket; *Propose for me* from a bucket, from `Unallocated` and in EUR from outside. The refusal by the command that "Room under a limit" describes occurred as written, wrote nothing and offered the raise.
  - The fixes after the review were reviewed a second time and approved.
  - Hand mutations, all caught: a share added as a second line; the remainder not compared in the ask's confirmation; the final check without the "what the caps cut" rule; a lender share with a new ID; the policy not kept on save.
  - After the merge (25 Dec 2026), on `fintrack_e2e_29b` (dropped; the app was stopped), the two cases left open: *Propose for me* in EUR from a EUR bucket, and a preselected loan with a bucket as the source (ticked and unticked; an older loan lent by the source is not preselected). Entries and `Available` read back; 1280 light and 360 dark. 67 checks, all passing after one wrong field name in the script was fixed; no defect.
- **Not verified:** CI (runs on the pull request).
- *Merged as PR #127 (`8a6bba3`); CI green on the pull request and on `main` (5052 tests, 3 explicit skipped).*
