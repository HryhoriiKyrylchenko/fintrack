# Step 9. Chart labels, donut tooltip and focus (M)

Status: todo. Branch: `stage-2c/09-charts-and-focus`. Plan: [stage 2c](../stage-2c-plan.md).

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
