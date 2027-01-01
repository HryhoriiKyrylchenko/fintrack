# Step 7. Time zone and number format offer every option (R)

Status: todo. Branch: `stage-2c/07-settings-fields`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E21](decisions.md#e21).

- **Agent:** `frontend-implementer`
- **Depends on:** 5
- **Goal:** opening either field shows all options; typing filters them.

## What we do (tests first)

1. A browser test in `tests/FinTrack.E2E.Tests/Behaviour`: with saved settings, open each filled field and expect more than one option, then type and expect fewer. **See it fail first.** That proves or refutes the cause, which so far is only read from the code and MudBlazor's documentation.
2. If confirmed: `Strict="false"` on both `MudAutocomplete` fields of `SettingsForm.razor`. If not: find the cause with the skill `fix-bug`, and note it here.
3. Look at the opening time with every option in the list (`MaxItems` is null; some hundreds of entries). If it is slow on a phone width, say so in the Result note before changing anything.
4. The same form on first run.

## Done when

- The new test fails without the change and passes with it.
- Choosing *Germany* in the format field and saving works by keyboard alone (existing keyboard helpers).
- Screenshots of both open fields at 360 px dark and 1280 px light.
