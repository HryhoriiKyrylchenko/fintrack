# Step 23. Web: screens show several currencies (C)

Status: todo. Branch: `stage-2c/23-web-several-currencies`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E12](decisions.md#e12), [E17](decisions.md#e17) (CSV), [E18](decisions.md#e18).

- **Agent:** `frontend-implementer`
- **Depends on:** 22
- **Goal:** every screen reads the lists of steps 21 and 22; with one currency it looks as before.

## What we do (tests first)

1. What the plans ask for comes from `dues`, one line per currency.
2. Overview cards, bucket list, target selects: the converted total with its date, then one line per currency. One currency: one line, as today.
3. Reports: monthly (new lines, the split), bucket history (total chart, a table with the currencies), CSV columns last.
4. Forms that show what a bucket has use the place of the chosen account.
5. The old single figures, `DueByPlans` and `Shortfall` included, are no longer read (`git grep`), so that step 24 can remove them.
6. Data with several currencies does not exist yet: view models are tested with built answers, and the browser test intercepts the Api's answer (`Interception.cs`).

## Edge cases to test

Three currencies at 360 px; a total without a rate next to amounts that are there; yen beside zloty in one column; a long bucket name; the donut with a bucket below zero.

## Done when

- Screenshots with an intercepted answer of three currencies, 360 and 1280 px, light and dark.
- `git grep` for the old members in `src/Web` finds nothing (the list is in the Result note).
- The end-to-end suite is green.
