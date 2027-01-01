# Step 16. Web: split the two large forms; shared account parts (M)

Status: todo. Branch: `stage-2c/16-web-split-forms`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E15](decisions.md#e15) (preselecting), [E18](decisions.md#e18).

- **Agent:** `frontend-implementer`
- **Depends on:** 9, 15
- **Goal:** the forms are small enough to change, and the account field exists once. Nothing visible changes.

## What we do (tests first)

1. Split `AddEntryPage.razor` (706 lines) and `EntryFormModel.cs` (827) by kind of entry and by stage (form, summary).
2. Split `AllocatePage.razor` (999) by stage: form, ask, preview, confirmation.
3. `AccountSelect` (component): name and, for money that leaves, what the bucket holds there. Archived accounts are not offered.
4. `AccountPreselection` (plain class): the order of E15, with unit tests for each rung and for "nothing fits".
5. **"No account" while it exists:** both know the place `null`. `AccountSelect` offers "No account" only when the paying bucket has money there (entries from before step 17); it is never preselected when an account fits. Step 20 removes it.

Items 3 to 5 are used by no page yet; step 17 puts them in.

## Done when

- `AddEntryPage.razor` is below 400 lines and `AllocatePage.razor` below 500.
- No existing Web or browser test is changed, and the end-to-end suite is green.
