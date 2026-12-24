# Step 27. `Priority` and `RemainderPolicy`, back end (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/27-priority-remainder-policy`. (Step 19 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C14](decisions.md#c14).
- **Goal:** the inputs of automatic allocation (C14).
- **What we do (tests first):**
  - Bucket `priority` and `SetBucketPriority`.
  - The settings field and the additive `PUT` property.
  - Raw-BSON and 1b-documents tests; model test.
- **Done when:** saving unchanged settings still writes nothing; a missing field reads as `Ask`.
- **Depends on:** 22. **Agent:** `ledger`.

## Decided with the developer before the step

Interpretations of C14, reported to the developer with the step's plan (none changes the approved shape):

- **Command.** `SetBucketPriority(Id, Priority?)`, `POST /api/v1/buckets/{id}/priority`, body `{ "priority": 1 }`; absent or `null` clears. A document edit under Budget's ledger version, like `SetBucketHomeAccounts`: no entry, no client ID, no settings needed, 204. A value outside 1 to 99 is `validation.failed` at `priority` (400, from the validator); then `bucket.not_found` (404) and `bucket.archived` (422), both also when clearing. The same value again, or clearing an absent priority, succeeds and writes nothing (after the checks). No new error code.
- **Which buckets.** Savings, investment and `Unallocated` alike: C14 names no exception, and the priority only shapes a proposal. Several buckets may share a priority; ties are step 28's.
- **Lifecycle.** Rename, archive, unarchive, home accounts and goal keep the priority, and setting it keeps them.
- **Contract.** `priority` (a whole number or `null`): an `init` property, last, on `BucketDto` and `BucketSummaryDto`. Lists keep their order.
- **`RemainderPolicy`.** An enum (`Ask`, `ExtraDeposit`, `RepayLoan`, `Prepay`) on `OwnerSettings`. `Ask` is stored as an absent element `remainderPolicy`, so stored settings are unchanged and there is one stored shape for it; the other values are stored by name. `SaveOwnerSettingsRequest` gets it last with the default `Ask`, `OwnerSettingsDto` as a last, additive property. `PUT` replaces all settings, so a body without it means `Ask` (C14). `OwnerSettings.Change` and `HasValues` take it without a default, so no caller can reset it by accident.
- **Web unchanged.** Until step 29 the Settings page always sends `Ask` (the request's default is written out), so saving there resets a policy set through the Api, and with such a policy stored *Save* is enabled without an edit. Nothing uses the policy before step 28, and only the Api can set it. Step 29 must send it and keep it in `OwnerSettingsState`.
- **One slice:** two small fields along an existing pattern.

## Result (24 Dec 2026)

- **Built:** a bucket's optional `priority`, set and cleared with `SetBucketPriority` (`POST /api/v1/buckets/{id}/priority`) and returned on the bucket list and the overview; the owner setting `remainderPolicy` on `PUT` and `GET /api/v1/settings`. Nothing reads either before step 28. ARCHITECTURE 3, 4.1 and 4.7 and `docs/DECISIONS.md` are updated; steps 28 and 29 have notes from this step.
- **Decisions taken during the step** (each accepted by the reviewer):
  - The command `SaveOwnerSettings` defaults the policy to `Ask`, like the request; the domain's `Create`, `Change` and `HasValues` require it.
  - The domain throws for a priority outside 1 to 99 and for an undefined policy (bugs; the validators refuse them first).
  - Reading a stored bucket checks no bounds, and a stored string `"1"` reads as 1 (the driver's default). Only the app writes the field; step 28's note says not to rely on the bounds.
  - `BudgetModelTests` gained `SetPriority` and `SaveSettings`, each accepted and rejected.
  - The weight of the bulk pauses in `BudgetModelTests` went from 4 to 8. An accepted `ChangePlanPauses` was missing in one run with `CsCheck_Time=20`, which replaces the 600 histories by a time: a busy machine ran only 466 to 512. Accepted per 600 histories: about 9 before (8 runs, minimum 4), about 20 after (20 runs, minimum 10). CsCheck documents no way to keep a fixed count when the variable is set.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 4884, failed 0, skipped 3 (step 26: 4795). The model tests with `CsCheck_Time=20`.
  - End to end through the Api on a throwaway database (dropped), 181 checks: values, bounds and wrong shapes, every failure code and the order, no write for an unchanged value, the lifecycle, equal overview figures and an unchanged journal, the four policies, a `PUT` without the policy, the stored documents, one restart. Run before the review fixes, which changed only tests and docs.
  - Hand mutations, all caught: `Rename` dropping the priority; `WithPriority` dropping the profile; `HasValues` ignoring the policy; `Ask` always written; the function dropping the policy; no archived check when clearing.
- **Review:** approved, no critical or major finding. Fixed: the description of what the Settings page sends, and step 29's note; `WithPriority` was not checked to keep every other field; a storage test accepted any exception; the wording of ARCHITECTURE 3; the note on the generator weights; the stored bounds noted for step 28.
- **Not verified:** CI (runs on the pull request).
- *Merged as PR #123 (`c3c4194`); CI green on the pull request and on `main` (4884 tests, 3 explicit skipped).*
