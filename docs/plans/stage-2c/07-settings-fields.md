# Step 7. Time zone and number format offer every option (R)

Status: done. Branch: `stage-2c/07-settings-fields`. Plan: [stage 2c](../stage-2c-plan.md).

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

## Result

- **Built:** `Strict="false"` on both `MudAutocomplete` fields of `SettingsForm.razor`, which the Settings page and first run share. `BehaviourTests.Settings.cs` (new) has three browser tests: each filled field opens its whole list and typing narrows it, and *Germany* is chosen and saved by keyboard alone. `StartTests` opens both lists on first run.
- **The cause is confirmed** in a browser on the old form: the search got the text of the saved value. The time zone listed 1 option; the format listed none, because its label ("Polish (Poland) ... pl-PL") matches no locale.
- **Settled during the step:**
  - Opening means a click or the down arrow. Tabbing onto a field opens nothing.
  - Where the list stands is MudBlazor's behaviour, left as it is. Its code asks to scroll to the current value, but in 24 of 24 openings the list stood at the top, with the current value highlighted out of view. Enter right after opening keeps the saved value (8 of 8).
  - At 360 px the format list can open upward and then covers the upper half of the field's label.
- **Opening time** at 360 px (desktop Edge, 6 openings per field, until the options are painted): 151 to 421 ms; with the CPU slowed 4 times 753 to 1265 ms. A slow phone may therefore need about a second. Nothing was changed for it.
- **Found in review** (APPROVE): two MINOR findings on the wording of the handover notes, settled in this note.
- **Verified:**
  - `verify.ps1`: 5424 tests, 0 failed, 24 skipped (explicit), 0 warnings, Sonar 0 findings. Browser suite: `BehaviourTests` 17 of 17, `StartTests` 1 of 1.
  - End to end on `fintrack_e2e_7_*` (dropped): 313 time zones and 239 formats, on first run and on the Settings page, the same in an en-US and a pl-PL browser. Typing and leaving without a choice restores the saved value, an emptied field shows its message, and neither can be saved. German format and a new time zone were saved by keyboard alone. At 360 px the last option can be chosen and the page does not scroll sideways.
  - Four mutations, as browser runs in a separate worktree because `mutate.mjs` does not see explicit tests; all caught. Without `Strict="false"` on both fields all three new tests and `StartTests` fail; on the time zone alone, its test and `StartTests`; on the format alone, its test, the keyboard test and `StartTests`. With a time zone search that ignores the text, the time zone test fails.
  - Screenshots of both open fields at 360 px dark and 1280 px light.
- **Not verified:** a real phone, and browsers other than Edge. The scenario of phase 2 (`Phase2Scenario`) was not run locally; CI runs it on the pull request.
- **Seen, not from this step:** typing a whole format label finds nothing, because the search looks at the name and the code separately. `zh-CN` is not among the formats (`zh-Hans-CN` is), so a browser set to it would probably be offered en-US on first run (read in the code, not run).
- *Merged as PR #162 (`a6a0a8c`); CI green on the pull request and on `main` (5424 tests, 24 explicit skipped).*
