# Step 26. Web: goals (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/26-goals-web`. (Step 18 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** set a goal date in the limit dialog; the card shows "X a month to reach Y by <month>" and "On track for <month>" or "Not reached with the current plans".
- **What we do:** the dialog field, the card line and resource texts, with form and view tests.
- **Done when:** both widths and themes.
- **Depends on:** 25. **Agent:** `frontend-implementer`.

## Decided with the developer before the step

Interpretations of the goal above and of [C16](decisions.md#c16), reported to the developer with the step's plan:

- **Field.** `BucketLimitDialog` gets a month field "Goal date" (`MonthField` with `AllowNone`, "No goal date"), prefilled from `BucketSummaryDto.Goal`, from the owner's current month on. It is hidden while "No limit" is on. A stored month that has passed is shown and may stay unchanged; a newly chosen past month is refused before sending with `goal.month_past`.
- **Two writes, one dialog.** Only what changed is sent: the limit first (`SetBucketLimit`), then the goal (`SetBucketGoal`), because a goal needs a limit in force. Nothing changed is refused before sending. A note belongs to the limit's entry, so a note without a limit change is refused before sending, never dropped silently.
- **Partial success.** When the limit was saved and the goal then fails, the dialog says that the limit is saved and the goal date is not, with the reason. A retry sends only the goal. Going back starts from the saved limit with a new entry ID (the old ID with another amount would be `entry.id_reused`). When the limit's own answer was lost, a retry sends the same ID and the same body. The page reloads after the dialog closes in any way once something was sent.
- **Removing the limit** sends no goal request: the target month is kept (step 25), and the summary says that the goal date stays and counts again when a limit is set.
- **Overview card,** under the limit's progress, only with a limit and a goal and while the limit is not reached:
  - "X a month to reach Y by <month>"; when the target month has passed (`requiredMonthly` null): "The goal date, <month>, has passed";
  - "On track for <month>" when the forecast is not after the target; "Expected in <month>, after the goal date" with a warning icon when it is; "Not reached with the current plans" with a warning icon when there is no forecast.
  - Every figure is the Api's; the card only compares two months.
- **Unchanged:** the Buckets list (the limit column and line), "Needs attention", contracts and the Api.

## Result (24 Dec 2026)

- **Built:** `BucketLimitForm` yields `BucketLimitChanges(Limit?, Goal?)` and sends the limit first; `BucketLimitDialog` has the "Goal date" field; `BucketsClient.SetGoalAsync`; `BucketsPage` reloads whenever something was sent; `OverviewView` and `OverviewCardExtras` show the two goal lines; `ApiClient.IsAnswerLost`, shared with `BulkRefusal`; resource texts; DESIGN and GETTING-STARTED. No contract, Api or storage change.
- **Refines the decided block:**
  - Partial success: when the goal date is refused, the dialog says that it is not saved; when its answer was lost, that this is not known, also if a later retry is refused. Only a successful goal write clears it.
  - After a lost answer, the limit or the goal date is sent again even when changed back, because the stored value is unknown. The limit keeps its entry ID: if the first write landed, the same body writes nothing and another one gets `entry.id_reused`; if it did not land, a redundant but harmless `LimitChanged` can be written. "No limit" is then offered even if there was no limit before.
  - "No limit" drops an edited goal date, and the summary says so; after a lost goal answer it says that it is not known whether the date was saved.
- **Decisions taken during the step** (each accepted by the reviewer):
  - The action and the title stay "Set limit" and "Set the limit of X"; the confirm button is "Save changes" and the snackbar "Your changes to X are saved."
  - An empty limit field while a limit is in force is an error, not "keep the limit".
  - A goal date on a bucket already at its limit is allowed, as in the Api; the card shows only "Goal reached".
  - "No goal date" switched off starts at the stored month, else at the current month.
  - The picker disables past months, so the refusal before sending is a safety net that only form tests reach.
  - A passed goal date shows both "has passed" and the forecast after it.
  - While an outcome is unknown, "Limit now" and "Goal date now" show the last value read.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 4795, failed 0, skipped 3 (step 25: 4730).
  - End to end through the UI on a throwaway database (dropped): scenario row 16 (200,00 a month, forecast M+4), every card state, each combination of changes with the requests sent, partial success with a retry and with a cancel, lost answers (one journal entry after a retry), a stored month that has passed. 360 and 1280 px, light and dark, no horizontal overflow. Only the Car part of the scenario was seeded. Run before the review fixes.
  - Hand mutations, all caught: the goal sent before the limit; the goal sent after a failed limit; the ID not renewed; a lost goal answer not remembered; `>` to `>=` in the forecast comparison; goal lines on a reached limit.
- **Review:** first round, one major finding (after a lost goal answer the dialog said that the goal date was not saved) and small ones, all fixed except the follow-up below; second round approved. Its remaining finding, the same wording under "No limit", was fixed afterwards with tests and not reviewed again.
- *Merged as PR #120 (`7f7e14f`); CI green on the pull request and on `main` (4795 tests, 3 explicit skipped).*
- **Follow-up, done after the step** (branch `fix/dialogs-while-saving`): Escape or a click outside closed a dialog while it was writing, so a refused goal date could be told to nobody. Now neither closes any dialog while it saves (`DialogClosing`), and a request that times out counts as a lost answer, so the dialog opens up again. After a lost limit answer, the summary says that "Limit now" may be out of date. Checked in the browser on a throwaway database (dropped): the archive, rename and limit dialogs during a held save, closing again after a refusal, and the new texts of this step and of the follow-up.
- **Not verified:** touch input on a real phone.
