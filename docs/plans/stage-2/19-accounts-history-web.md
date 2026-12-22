# Step 19. Web: an account's balance history; the Journal without balances (M)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/19-accounts-history-web`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C22](decisions.md#c22).
- **Goal:** recorded balances are seen and corrected where they belong, on the Accounts tab. The Journal shows Budget entries only.
- **What we do (tests first, `FinTrack.Web.Tests`):**
  - *Accounts tab:* each account opens its balance history (`GET /v1/accounts/{id}/balances`). The history shows date, balance, note and group. A reversed observation is struck through and names its reversal, as the Journal does.
  - *Reverse:* on an active account's effective observation, with the Journal's confirmation dialog and its texts, through `POST /v1/accounts/balances/reversals`. A refusal shows its code's text (`account.archived`, `entry.already_reversed`).
  - *Plain classes:* `AccountsClient` gains the history and the reversal; `BalanceHistoryView` builds the rows.
  - *Journal:*
    - the balance branches of `JournalRow` go, and `MovesNoMoneyType` no longer names `BalanceObserved`;
    - `JournalBalanceRowTests` is deleted, and its cases that still apply move to the history's tests;
    - unused resource texts are removed, with the guard tests updated.
  - *Record balances and Reconcile pages:* unchanged apart from namespaces.
- **Done when:** a balance is recorded, seen in its account's history, reversed there and recorded again; the Journal lists no balance; 360 and 1280 px, light and dark.
- **Depends on:** 17. **Agent:** `frontend-implementer`.

## Result

- **Built** (by `frontend-implementer` on Sonnet, one call; the layout fix and the review's fixes by the orchestrator):
  - `Accounts/BalanceHistoryView.cs` (the view and `BalanceHistoryRow`) and `Accounts/BalanceHistoryDialog.razor`, opened from each account on the Accounts tab (an icon button in the table, a text button on the cards). Each row: day, balance, note, a "Recorded with other accounts" chip for a group; a reversed balance is struck through with a "Reversed" chip; *Reverse* only on an effective balance of an active account. Loading, error and empty states (the empty state links to Record balances).
  - `AccountsClient.BalanceHistoryAsync` and `ReverseBalanceAsync`; `ReverseEntryDialog` (the Journal's, with its texts) sends a balance reversal (`Form.IsBalance`) through the Accounts Api. A refusal stays in the dialog with its code's text.
  - Journal: `JournalRow` lost its balance branches and its `accounts` parameter; `MovesNoMoneyType` no longer names `BalanceObserved`; `JournalPage` and `LoanHistoryDialog` no longer load accounts. `JournalBalanceRowTests` deleted: the reversal title, the dialog text and the archived-account gate moved to `BalanceHistoryViewTests`; the unknown-account, Journal-line and switch cases dropped, since the Journal shows no balances and the dialog always has its account. `ABalanceObservedEntry_IsNoLongerSpecial` pins that a stray `BalanceObserved` entry is an ordinary row.
  - Texts: `Journal.Line.BalanceObserved` and `Journal.ForAccount` removed (guard list updated); `Journal.Type.BalanceObserved` and `Journal.TheType.BalanceObserved` kept, since Budget's V1 enum still has the member and two guard tests loop over it; `Journal.AllHidden.*` no longer mention balance entries.
  - Docs: DESIGN (Accounts and reconciliation) and GETTING-STARTED (the Journal paragraph) describe the balance history and its reversal.
- **Refines the decided block** (each accepted by the review):
  - The history is a dialog, as `LoanHistoryDialog`.
  - "Names its reversal" is a "Reversed" chip and a struck-through balance, as the Journal marks a reversed entry. `BalanceObservationDto` carries only `ReversedBy` (an ID); dating the reversal would change the contract, which a Web step does not do.
- **Found during the step:** untracked copies of the Budget account functions and tests that step 17 deleted (dated 6 Dec) reappeared in the working tree, most likely restored by Synology Drive, and broke the build; deleted with the developer's OK.
- **Review:** `code-reviewer`, one round: CHANGES REQUIRED for one MAJOR (GETTING-STARTED still said reversing a balance was not available) and four MINORs (a literal `\n` in the `AccountsTab` comment, DESIGN still saying "naming its reversal", the `Journal.AllHidden.*` texts naming balance entries, the handover naming a moved test that did not exist); all fixed by the orchestrator. Open NITs: a refused reversal followed by Cancel does not reload the history (the server refuses again, so harmless); the cards have the history button in its own action row above Rename and Archive (checked at 360 px, acceptable).
- **Verified:**
  - Release and Debug builds 0 warnings; `dotnet test` (Release) total 4270, failed 0, skipped 3 (main: 4269; Web tests 1381).
  - End to end on `fintrack_e2e_19` (offline rates, dropped afterwards): a balance recorded, seen in its account's history, reversed there through the confirmation dialog, shown struck through, recorded again; a group record shows its chip; no Reverse on a reversed row or an archived account; the empty state; the Api refuses a repeated reversal (`entry.already_reversed`) and one on an archived account (`account.archived`); the Journal page and `GET /v1/journal` list no balances (`budget_journal` empty, the entries in `accounts_journal`). Screenshots at 360 and 1280 px, light and dark.
  - The run found the Reverse button clipped to "Rev" at 360 px on a group row; fixed (`.fintrack-history-row__text` in `app.css`, `flex-shrink-0` on the button) and re-checked on `fintrack_e2e_19b`: no horizontal overflow at 360 and 1280 px, the button whole inside its row. A long note wraps in a narrow column at 360 px.
  - Hand mutations, each caught by `FinTrack.Web.Tests`: `CanReverse` without the active-account condition; `IsReversed` always false; a wrong reversal route; the reversal title's account and balance swapped; `BalanceObserved` back among the entries that move no money. Afterwards `dotnet build --no-incremental`.
  - LF endings, `git diff --check main` clean, no new characters above U+007F.
- **Not verified:** a refusal's text inside the confirmation dialog in the browser (the screenshot script cannot act between two tabs; the Api codes and their texts are tested); widths between 360 and 1280 px.
- *Merged as PR #109 (`c276270`); CI green on the pull request and on `main` (4270 tests, 3 explicit skipped).*
