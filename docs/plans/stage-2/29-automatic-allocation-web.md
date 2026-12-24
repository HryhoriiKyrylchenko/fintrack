# Step 29. Web: priorities and automatic allocation (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/29-automatic-allocation-web`. (Step 21 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C14](decisions.md#c14), [C15](decisions.md#c15).
- **Goal:** the owner can use C14 and C15 in the browser.
- **What we do:**
  - Priority in the bucket dialog; remainder policy in Settings.
  - The allocation page gains *Propose for me*, a proposal built by priority, and the ask step (order the tied targets, preview again).
- **Done when:** scenario rows 17 and 18 through the UI; both widths and themes.
- **Depends on:** 28. **Agent:** `frontend-implementer`.

## Notes from step 27

- `PUT /v1/settings` without `remainderPolicy` means `Ask`. Until this step the form always sends `Ask`. It must load the policy (`SettingsFormModel.FromSettings`), compare it (`ToDto`, `HasChanges`; today a stored policy other than `Ask` enables *Save* without an edit) and send it (`ToRequest`), and `OwnerSettingsState.SaveAsync` must keep it in the settings it builds from the request.
