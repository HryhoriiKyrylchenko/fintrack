# Step 8. Forms return to where they were opened; messages close (M)

Status: todo. Branch: `stage-2c/08-form-return`. Plan: [stage 2c](../stage-2c-plan.md).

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
