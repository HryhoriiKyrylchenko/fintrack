# Step 9. Chart labels, donut tooltip and focus (M)

Status: done. Branch: `stage-2c/09-charts-and-focus`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E27](decisions.md#e27).

- **Agent:** `frontend-implementer`
- **Depends on:** 8
- **Goal:** the small faults that step 33 of stage 2 left open are fixed.

## What we do (tests first)

1. The donut's tooltip stays inside the window at 1280 px with a name of 60 characters and an amount in the hundred millions: cut the name with an ellipsis; the amount is never cut.
2. Month labels do not overlap at 360 px when the amounts are in the millions: fewer labels, chosen in `ChartText` with a unit test for 12 and 120 months.
3. After a refused save the focus goes to the error text (forms) or stays in the dialog, on: *Add entry*, *Allocate*, *Record balances*, *Pause plans*, *Resume plans*, Settings. One helper, not six copies.
4. A focus test for *Resume all*.

## Done when

- Browser tests in `BehaviourTests.Focus.cs`: for each form of item 3, after a refused save `document.activeElement` is not `body`; the *Resume all* test passes.
- Browser test: the tooltip's box is inside the window at 1280 px; no two label boxes of the axis cross at 360 px.
- Screenshots of both charts at 360 px dark and 1280 px light.

## Decided during the step

- **The donut has one tooltip at every width.** The app's own one replaces MudBlazor's from 1280 px on. Name on one line with an ellipsis, amount and share below it. So below 1280 px a long name is now cut too, where it wrapped before; the legend and the table hold it whole.
- **Four month labels at most on a phone** (was six), whatever the amounts. Twelve on a wide screen, as before.
- **The focus goes to the explanation of the refusal,** also where that is a notice and not an error (the stale and loan notices of *Allocate*), and also when the refusal leads back to the form: then the heading does not take it. A refused preview on *Allocate* counts as a refused save.
- **A check in the browser that sends nothing takes no focus:** the pressed button stays enabled and keeps it. An alert of a failed load takes none either.
- **First setup** shares the settings form, so it behaves the same. Dialogs are unchanged; none of the six forms saves in one.
- **The focus ring** on the explanation is the browser's own.

## Result

- **Built:**
  - `ChartPointTooltip`: the donut's own tooltip at every width, the name cut with an ellipsis and the figures on their own line.
  - `ChartText.LabelInterval`: at most four month labels on a phone.
  - `Shared/ErrorFocus` and `Shared/ErrorFocusTarget`: the one helper for the focus after a refused save, used by `ErrorAlert`, `RefusalAlert`, the settings form and the notices of *Allocate*.
- **Found in the checks:**
  - End-to-end run: the focus ring covered the alert's rounded border; fixed.
  - Review (APPROVE twice, MINOR findings only): the tooltip test passed also when no name was shown, two test names and a sentence in DESIGN 10 said too much; all fixed.
- **Verified:**
  - `verify.ps1`: 5546 tests, 0 failed, 46 skipped (explicit), 0 warnings, Sonar 0 findings.
  - Browser suite on the final code: `BehaviourTests` 36 of 36, `ChartLayoutTests` 3 of 3. On the unfixed app the 7 refusal tests and both label tests failed; *Resume all* passed there too, since the page already moved the focus. The old tooltip ended at 1296 px of 1280, measured by a probe that was removed.
  - End to end on `fintrack_e2e_9_*` (dropped), before the fix of the ring: 9 of 9 rows. Tooltips at 360 and 1280 px; the labels of all three charts for every period; focus by keyboard after a first and a second refusal; failed loads; checks that send nothing.
  - Five hand mutations, all caught by `FinTrack.Web.Tests`. The refusal handling in the pages was not mutated: only the explicit browser tests cover it.
  - Screenshots of the donut and the line chart at 360 px dark and 1280 px light.
- **Not verified:**
  - A rule refusal in Settings, first setup and the form stage of *Allocate*: refused by a failed connection only. First setup at 1280 px.
  - The notice of *Allocate* that the loan cannot take the remainder (only read).
  - The fixed ring anywhere but on *Add entry* at 360 px dark.
  - A real mouse, a screen reader, a real phone, and browsers other than Edge.
- **Seen, not changed:**
  - At 1280 px and a period of one year, the last point (*Today*) has no label on any of the three charts. The interval for wide screens did not change in this step; `main` was not checked.
  - At 360 px, Tab after a refusal can put *Back* behind the bottom bar, and after *Review* with no balance entered the message can lie below the window.
  - After a successful save in Settings the focus is on the body. Dialogs do not move the focus to a refusal.
- *Merged as PR #165 (`2e9e689`); CI green on the pull request and on `main` (5546 tests, 46 explicit skipped).*
