# Step 8. Forms return to where they were opened; messages close (M)

Status: done. Branch: `stage-2c/08-form-return`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E20](decisions.md#e20).

- **Agent:** `frontend-implementer`
- **Depends on:** 7
- **Goal:** after saving, the owner is back where they started and reads what was saved.

## What we do (tests first)

1. `ReturnAddress` (plain class, `FinTrack.Web.Tests`): parses `from`, accepts only known pages of the app with their query, refuses an absolute address, `//host`, a backslash, an encoded one, and the forms themselves; its default is Overview. Property test: whatever the input, the result is a page of the app.
2. Every link to `entries/new`, `allocate` and `accounts/balances` carries `from`: Journal, Loans (Borrow, Repay), Plans and a plan's page (Contribute), Overview, the three report tabs, Accounts, Reconcile. `AddEntryPage` passes it on to `allocate`. One helper builds these links; a guard test finds a link without it.
3. After saving, *Add entry* and *Allocate* go to `from` with `replace: true`; *Record balances* goes to Accounts, or to Reconcile when it came from there. The adjustment from Reconcile keeps its way back.
4. The second button *Confirm and add another* on *Add entry* and *Allocate*, with today's behaviour. *Confirm* stays the main button.
5. `SavedMessage` (one helper): the texts of E20 with `MoneyFormatter`; 10 seconds with a button, 5 without. *Overview* only after *Confirm and add another*; *Reconcile* after *Record balances* unless it came from there. A guard test forbids `config.Action` elsewhere.
6. `docs/DESIGN.md` 8 and 9 as built. The browser tests that expect the form to stay open.

## Edge cases to test

A reload of the form keeps `from`; a refused save stays on the form; two quick clicks still write one entry; the message for JPY has no decimals; a bucket name with quotes or markup is shown as text.

## Done when

- Browser tests: *Contribute* from Plans ends on Plans with "Deposit saved: ..."; *Repay* ends on Loans; without `from` it ends on Overview; *Confirm and add another* shows an empty form and a message with *Overview*.
- A browser test sees a message with a button disappear by itself within 15 seconds.
- *Back* after saving does not open the empty form.

## Decided during the step

- **Record balances** returns only to Accounts or to Reconcile; any other start means Accounts. Opened from the dialog of an account's balances, it returns to the Accounts tab with the dialog closed.
- **An adjustment that settles a difference of Reconcile** has no *Confirm and add another*, because it settles one difference. A plain adjustment has it.
- **The main button keeps its label,** *Confirm and save*.
- **"Raise the limit and save" keeps the intent of the button pressed first.** On *Allocate* the raise can be known before any press; then it is the only button and the form returns. A second raise button was not added.
- **Dates in messages** use the owner's short date, as everywhere in the app, not the month name of E20's example.
- **Allocation message:** the amount is what the summary shows as taken, and the lines are the lines sent, so *Repay all* counts one line per loan. A raise is not named, as E20 has no text for it.
- **Transfer message:** the amount sent, with the fee. Both amounts of a conversion come with step 25.
- **Two equal messages both show,** so that a second equal entry is confirmed too.
- **Journal:** the bucket, plan and loan filters return, because they are in the address. The period and the switch for entries that move no money are not in the address, as before this step, so they start again.

## Result

- **Built** (`src/Web/FinTrack.Web/Forms`): `ReturnAddress` (what counts as a start), `FormLink` (a form's address is not a string and becomes a link only with its start), `AfterSave` (where a form goes, and the message's button) and `SavedMessage` (texts, 5 and 10 seconds). All three forms and every link to them use these, also those the step did not name: the Overview's list of what needs attention, *Repay all* on Loans, and the dialog of an account's balances.
- **Also fixed, older than this step:** `buckets?tab=accounts` showed the Buckets tab until the load ended, because Blazor calls `OnParametersSet` only after `OnInitializedAsync` has completed. *Record balances* returns there, so it became the first thing seen after saving. A browser test holds the answer back; it failed before the fix.
- **Found in review** (APPROVE twice): three MINOR findings in the first (a sentence missing in DESIGN 8, the handover, and a guard regex that missed an address followed by an interpolation), all closed; none in the second.
- **Verified:**
  - `verify.ps1`: 5531 tests, 0 failed, 36 skipped (explicit), 0 warnings, Sonar 0 findings.
  - Browser suite: `BehaviourTests` 29 of 29 on the final code. `StartTests` and `Phase2Scenario` 1 of 1 each, before the fix of the tab.
  - End to end on `fintrack_e2e_8_*` (dropped), before the fix of the tab: 12 of 12 rows. Returns to a filtered Journal, two report tabs, a plan's page, the Overview, Accounts and Reconcile; the split link of a repayment through a reload; the limit raise on *Add entry* with both buttons; a refused save; the texts, also in JPY; ten crafted starts on *Add entry*, all ending on the Overview; *Back* never opened an empty form.
  - Time on screen, with the fade: a message without a button is gone after 8 seconds, one with a button after 13.
  - Six hand mutations, all caught.
  - Screenshots at 360 and 1280 px, light and dark; no sideways scrolling at 360 px.
- **Not verified:** the limit raise on *Allocate* and *Record balances* from the dialog of an account's balances (both only read in review); a crafted start on *Allocate* and *Record balances* in the browser; a real phone, and browsers other than Edge.
- **Seen, not changed:** at 360 px the message covers the page's heading while it shows, and on the Journal also *Add entry*.
- *Merged as PR #164 (`dd46e5a`); CI green on the pull request and on `main` (5531 tests, 36 explicit skipped).*
