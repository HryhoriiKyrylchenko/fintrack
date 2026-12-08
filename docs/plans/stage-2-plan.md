# FinTrack Phase 2 (Budget extensions): implementation plan

## Context

Phase 1b is complete and merged (step 20: PR #64, `c685928`): plans with carry-over, pauses, limits, loans without interest, `Adjustment`, manual allocation, the overview extras and "needs attention". 3090 tests, 3 explicit and skipped; CI green on the pull request and on `main`. Step 19 measured replay: 23 ms for the overview and 32 ms for one command on five years of history (1,796 entries), 70 ms and 79 ms on 6,156 entries. No stored projection is needed (decision log).

Phase 2 extends the Budget (ARCHITECTURE 8). The owner compares the app with a spreadsheet every month, so the plan delivers **reconciliation** and the **monthly report** first. Every step keeps the stored format readable: new fields are optional (`MapOptional`), new entry types and collections are additions, and nothing stored by 1a or 1b changes.

Status: approved 6 Dec 2026 by the developer, with every decision as written (C1 to C20), including the spec and DESIGN changes they mark and the new error codes. No new package. Tick a step's `[ ]` when its pull request is merged.

## Phase 2 scope

- **In, stage 2a (reconcile and report):**
  - a backup script;
  - accounts, recorded account balances and reconciliation per currency, with differences resolved by an `Adjustment`;
  - month-end history in the state builder;
  - historical FX rates;
  - the monthly report (table and CSV);
  - the Reports navigation;
  - bulk pause and bulk resume;
  - proportional repayment of a bucket's open loans;
  - the `run-local.ps1` build race.
- **In, stage 2b (charts, goals, automatic allocation):**
  - net worth over time, bucket history, plan versus actual and allocation share, each as a chart with a table and CSV;
  - category colours;
  - goals with a date;
  - `Priority` and `RemainderPolicy`, with automatic and semi-automatic allocation;
  - database-side journal paging with a server-side type filter;
  - a marker on a plan version superseded in the same month;
  - mutation testing and replay timing, then verification.
- **Not in phase 2:**
  - stored projections and period snapshots (C9; rule 6: the step-19 figures need neither);
  - per-bucket `RemainderPolicy` (C14);
  - per-account entries (C3);
  - negative account balances (C2);
  - the full JSON export (C17).
- **Later (unchanged):** loan interest, cross-currency loans, reversing a whole group in one action, notifications.
- **Other phases:** Investments (accounts that hold assets, market value, portfolio charts), Integrations (imported balances as drafts), Cloud, and any AI or LLM code.

## Decisions (C1 to C20)

Numbered **C** so they cannot be confused with D1 to D17 (1a) and B1 to B23 (1b). The ones that change the spec or DESIGN are marked **(changes the spec)** or **(changes DESIGN)**, and step 1 records them.

**C1. Size and order: two stages in one plan, with a checkpoint.**
- *Options:*
  - (a) one stage of about 25 steps;
  - (b) two plan files, 2b planned after 2a;
  - (c) one plan with stages 2a and 2b, and a verification step at the end of 2a.
- *Recommended: (c).* 2a gives the monthly routine first: reconcile the accounts, then read the month's report, which is what you compare with the spreadsheet. Bulk pause and proportional repayment are small and complete the plans and loans you already use. 2b holds what is new to the UI (charts) and the most complex rule work (automatic allocation), so it benefits from 2a's lessons.
- *Why one file:* the design questions of 2b (colours, navigation, `Priority`) shape 2a's contracts and the Reports page, so they are decided now; only their steps wait. The 2a checkpoint (step 14) runs its part of the scenario and syncs the docs, so the app is usable and documented at that point.
- *Rejected:* (a) gives no usable point in between. (b) would decide navigation and colours twice.
- Branches are `stage-2/NN-short-name`, numbered through both stages.

**C2. Accounts: a mutable document; balances are journal entries. (changes the spec)**
- *The account:* `Account` is a mutable document in `budget_accounts`, like `Bucket`. It has `name`, `currency`, `kind` and `status`, and is committed under the ledger version.
  - Name rules are as for buckets: unique among active accounts, compared without case (`account.name_taken`).
  - Kinds in phase 2: `Bank`, `Cash`, `Other`, all money in one currency. `Exchange`, `Wallet` and `Broker` join with Investments as additive enum members, and so does "holds assets" (the extension point of 4.8 and 5.1).
  - Archived, never deleted, and only when its latest recorded balance is zero or it has none (`account.not_empty`). Unarchiving works as for buckets.
- *A recorded balance* is a journal entry `BalanceObserved`: the common fields, then `accountId` and `balance` (Money in the account's currency, zero or above). `OccurredOn` is the day the balance was read, never in the future.
  - It moves no money and is not a definition entry, so invariant 6 does not apply. Reversible, with no dependents.
  - An account's balance on a day is its latest effective observation dated on or before that day (the later in replay order on one day), derived by replay (invariant 10).
- *Why an entry, not a field:*
  - Rule 6 and invariant 10: the history of what the bank said is evidence, and a field would overwrite it.
  - A mistake is corrected by a reversal, visible in the Journal.
  - Imported balances in phase 5 become drafts of the same entry (`Source = Import:<name>`, `ExternalId`), and rule 13 holds because only a confirmed draft writes it.
- *Why the account itself is a document:* its name and kind change no replayed figure (the reasoning of D8 for buckets).
- *Command:* `RecordAccountBalances` writes one or more observations dated the same day, one client ID each and a `groupId` when there are several (B15). That is one sitting with the bank statements.
- *Rejected:*
  - a `balance` and `asOf` field on the account (loses history, cannot be reversed);
  - accounts as journal entries (a name has no history worth replaying).

**C3. Entries do not name an account.**
- 4.8 compares sums per currency. An `accountId` on every money entry would turn Budget into a bank ledger (out of scope, section 9) and would add a field to every form.
- The extension point stays: a later optional `accountId` (`MapOptional`) needs no upcaster.
- *Rejected:* an optional account on deposits and spends now, which would mean a half-tracked mix that reconciliation cannot use.

**C4. Reconciliation. (changes the spec)**
- *Query:* `GetReconciliation(asOf?)` (default: today), one row per currency.
- *Buckets side:* the sum of `Available` of the active savings buckets of that currency, `Unallocated` included, after every entry dated on or before `asOf`.
  - `Available`, not `NetContributed`: a borrow into another bucket would otherwise count twice, and money lent to the outside is not in any account.
  - Investment buckets are left out until phase 3. They hold net invested, not what the broker shows, so the difference would be market movement. The page says so.
- *Accounts side:* the sum of each active account's balance on `asOf`, each with its own date.
- *Difference:* accounts minus buckets.
  - All or nothing, like the FX total (decision log): an active account without an observation leaves the difference out with the reason `reconciliation.balance_missing`, naming the account.
  - When observations have different dates, the row says so. It is not refused.
- *Resolving a difference:* a proposal, then a confirmed write.
  - The answer proposes one `Adjustment`: `Unallocated` of the currency, the absolute difference, `Increase` when the accounts hold more. A decrease is proposed on `Unallocated` only when it holds enough; otherwise no bucket is preselected and the form asks for one (found in review of step 1).
  - The owner may choose another bucket. The Web app opens the existing adjustment form prefilled, with the note "Reconciliation on <date>" (editable, required).
  - Confirming sends the existing `AddAdjustment`. A decrease that would take the bucket below zero is refused as today (`bucket.insufficient_funds`).
  - No new write command and no stored draft. The proposal is a read, as the allocation preview is (B16), and rule 13's drafts arrive with imports (phase 5).
- *Rejected:*
  - a `Reconcile` command that writes the observations and the adjustment together: the owner should see the difference before choosing a bucket;
  - comparing per account: buckets are not per account (C3).

**C5. Historical FX rates. (changes the spec)**
- *Interface:* the kernel's `IFxRateProvider` gains `GetRatesOnAsync(dates, currencies)`, the rates in force on each date. The rate on a date is the stored set with the newest rate date on or before it.
- *When a date counts as covered:* only when the stored sets are known to be complete up to it, so a set stored by a current-rate fetch never stands in for days published after it (found in review of step 1: a set of Friday 27 Mar would otherwise answer for 31 Mar). The 7-day window bounds only the gap accepted for days without publication (weekends, holidays, Easter's 4 days). Step 7 settles the exact rule with the developer, including whether fetched ranges must be recorded (that would add stored data).
- *Fetching:* missing dates are fetched in **one** request of Frankfurter's time series (`/v1/{start}..{end}?base=EUR&symbols=...`, at most the existing 5 s time-out). Every returned day is stored as its own set in `ref_fx_rates`, keyed by (base, date) with the unique index it already has, so **the stored format does not change**. Phase 3's daily value history (5.7) reuses these sets.
- *A historical set is final:* it is never fetched again. Today's rule ("fetched today", the newest-stored fallback) stays only for current totals.
- *Never invent a value (13.4):* a historical date that is not covered and cannot be fetched (offline, time-out, a bad answer) is a gap with `fx.rate_unavailable`. It never falls back to a later or much older set. Each converted point carries its rate date.
- *Rejected:*
  - one request per month end: 60 requests for five years, each up to 5 s offline;
  - a backfill at start-up or on a timer: the app is not always running, and a timer adds a job for something on-demand covers.

**C6. Reports by replay: month-end checkpoints in the one state builder.**
- *Checkpoints:* `BudgetState.ReplayMonthEnds(buckets, journal, today, from, to)` (Domain) runs the same `Apply` once in replay order and keeps the state after the last entry of every month. Replay order starts with `OccurredOn`, so a checkpoint equals replaying the entries dated up to that month's end; a property test pins that.
  - Cost: one replay. 1.5 ms in memory at the realistic size; reading the journal stays the main cost.
  - The current month's point is today's.
- *Plans per month:* `PlanSchedule.StandingAt(plan, month)` gives what the month accrued, what was contributed in it (deposits and transfers linked to the plan, dated in the month) and the shortfall carried out of it. Accruals come from today's definitions: invariant 6 guarantees they are the same as they were at the time, except a plan created with a past start (its catch-up months) and, in a bucket with a limit, a money entry dated in the past or the reversal of one (it changes `NetContributed` and so the cap of later months), which count as known today (wording refined in step 6).
- *"As known today":* reports include every correction. A backdated entry changes a past month's report, as section 3 says for projections. Each report says so in a caption.
- *Where the code lives:* Domain (checkpoints, plan standing at a month); Application (report handlers, FX conversion); Contracts V1 `Reports` namespace (queries and DTOs, every field documented, since they are the future agent tools).
- *Rejected:*
  - replaying the journal once per month: 60 replays per request for no gain;
  - stored month-end snapshots (C9).

**C7. The monthly report.**
- `GetMonthlyReport(month)` answers one section per currency with:
  - **income** (`Deposit` only, invariant 5);
  - opening balances (their own line, never income);
  - spends;
  - transfers in and out between buckets (by currency; never income);
  - adjustments up and down, apart from everything else;
  - loans opened, and repaid (principal);
  - per plan: accrued in the month, contributed in the month, shortfall carried over at the month's end;
  - waived;
  - net worth at the start (end of the previous month) and at the end, and the change.
- The reporting-currency summary converts each currency's start and end at that month end's rate (C5), with the rate dates. A missing rate leaves the converted summary out with the reason; the currency sections stay. *Refined in step 8 with the developer: all or nothing per point (start, end), the change only when both have a rate.*
- A month after the current one is `report.month_in_future` (422).

**C8. Charts: MudBlazor 9.13, no new package. (changes DESIGN)**
- *Checked in the installed package's documentation:*
  - `ChartType.Line` and `Timeseries` with `ConnectNullPoints = false` draw a gap at a missing point;
  - `Bar`, `StackedBar` and `Donut` exist;
  - `ChartPalette` takes the category colours;
  - `TooltipTitleFormat`, `TooltipSubtitleFormat` and `YAxisToStringFunc` format tooltips and the axis;
  - `YAxisRequireZeroPoint` starts bars at zero.
- *Not supported:* a dashed series. DESIGN 12's dashed line is net invested on the portfolio chart (phase 3), so Budget does not need it. In phase 3 it is a CSS `stroke-dasharray` on that series, which DESIGN 2 allows.
- *Doubles for drawing only:* chart values are doubles, used only for drawing. Every figure a reader takes comes from the table ("show as table", DESIGN 10) and the tooltip, both formatted by `MoneyFormatter` from the DTO's decimals.
- Step 16 starts with a spike: if tooltips cannot carry the currency code in the owner's format, the tooltip shows the month and the table gives the figure. Any chart library would still need your approval (DESIGN 2), and none is proposed.

**C9. Period snapshots: not built; recorded as defined. (changes the spec)**
- The spec names them in section 8 without defining them. The only reading that fits the architecture is a stored month-end state used as a replay starting point, which is a stored projection (rule 6, invariant 10).
- C6's checkpoints give the same figures in memory, and step 19 shows no need, so they fall under the projection trigger: built only when measured replay requires it, with a test that snapshot equals replay. ARCHITECTURE 8 says so.
- A related idea, a "closed month" that refuses backdated money entries after a reconciliation, would be a new rule. Recorded under "Later", not phase 2.

**C10. Navigation: Reports, and a "More" item on phones. (changes DESIGN)**
- *Desktop:* the drawer lists every item: Overview, Buckets, Plans, Loans, Reports, Journal, Settings. Accounts live under Buckets as a tab ("Buckets | Accounts"); Reconcile is a page reached from the Accounts tab and from the Overview.
- *Phones:* a seventh item does not fit 360 px (DESIGN 8). The bottom navigation becomes five items: Overview, Plans, Journal, Reports and **More**. More opens a sheet with Buckets, Loans and Settings, and later Investments.
- This settles DESIGN 8's open "seventh item" now instead of in phase 3.
- *Rejected:*
  - a scrolling bottom bar (hidden items);
  - Reports only as a link from the Overview (no direct way back);
  - dropping Loans from the bottom bar without a More.

**C11. Category colours. (changes DESIGN)**
- *Assignment:* the Web app assigns DESIGN 4's first seven colours to the **active user buckets in creation order** (UUIDv7 order, from `GetBuckets`). Every chart and the overview card marker use the same assignment.
- *Grey:* `Unallocated` and "Other" (an eighth bucket onwards) are grey `#999999`.
- *What can change it:* only archiving or unarchiving, which are rare, deliberate acts.
- *Rejected:*
  - a colour per bucket stored in the document: a new user setting and form for a display matter;
  - counting archived buckets: slots would be used up by buckets never shown.

**C12. Bulk pause and resume: one group, no `BatchId`. (changes the spec)**
- *Pause:* `PausePlans` takes the scope chosen in the UI (a bucket's plans or every plan) as an explicit list of `{ planId, pauseId }` with `from`, `to?`, `mode`, `occurredOn` and a `groupId`. It writes one `PlanPaused` per plan in one commit.
- *Group:* B15's `GroupId` already means "entries of one user action", so a separate `BatchId` would be a second name for the same thing. 4.5 is updated.
- *All or nothing:* the command writes exactly the confirmed list, or nothing with the first plan's code. For example `plan.past_period_changed` or `plan.pause_overlaps`, with a `planId` parameter added.
- *What the UI offers:* only plans that would accept the pause (active, not ended, no overlapping pause in the months), all ticked.
- *Resume:* `ChangePlanPauses` resumes or changes several pauses in one group. Each pause can still be changed on its own (4.5).
- *Rejected:* skipping refused plans silently (DESIGN 1.6: what is written is what was confirmed).

**C13. Proportional repayment: an allocation line, not a new command.**
- A preview line kind `LoansOfBucket { lenderBucketId, amount }` expands into one loan line per open loan of that lender. The command is the existing `AllocatePayment` with the confirmed per-loan lines, so B16 holds unchanged: what is written is what was confirmed.
- *Weights:* each loan's outstanding principal, largest first.
- *Rounding:* each share is cut toward zero at the currency's precision, then the remaining minor units go one at a time to the loans in that order, skipping a loan already at its outstanding principal.
  - Plain `Money.Split` is not enough. Three loans of 1.00 with a payment of 2.99 split 0.99 each and put 0.02 on the first, which is 1.01 against 1.00 owed.
  - The lines sum exactly to the payment and none exceeds its loan (property tests).
- *Payment above the total outstanding:* the line is capped at the total (`LoanOutstanding`) and the remainder is chosen as in 1b.
- *Entry points:* *Repay all loans of <bucket>* on the Loans screen, and a line kind in the allocation form.
- *Rejected:* a separate `RepayLoansProportionally` command, a second write path for repayments.

**C14. `Priority` and `RemainderPolicy`. (changes the spec)**
- *`Priority`:* an optional bucket field (`MapOptional`, a whole number 1 to 99, 1 first), as 4.1 says, set with `SetBucketPriority`. It shapes only a proposal: never a balance, a past period or what is written. So it needs no history and is not an entry.
- *`RemainderPolicy`:* one **owner setting**, `Ask` by default. `budget_settings` gains an optional field, and `PUT /v1/settings` an optional property with the default `Ask`, so it is additive.
  - Values: `Ask`, `ExtraDeposit` (the bucket with the best priority and room left), `RepayLoan` (the oldest open loan), `Prepay` (the plan with the best priority).
  - It only preselects where the rest goes in a preview.
- *Per-bucket policy* is deferred: no meaning was found for a bucket's own remainder that the global choice does not cover.
- *Rejected:* `Priority` as a journal entry like the limit. The limit changes what months accrue; a priority changes nothing replayed.

**C15. Automatic and semi-automatic allocation: the engine still writes nothing.**
- *Automatic:* the preview takes a payment and `mode = Automatic`.
- *Semi-automatic:* fixed lines plus `mode = Automatic` for the rest.
- *How lines are built:* a pure `AllocationPlanner` (Domain) builds the lines that the existing `AllocationEngine` then caps. Buckets with a priority, best first; at equal priority, debts first:
  1. plan shortfalls, oldest first;
  2. open loans lent by those buckets, oldest first;
  3. then the current dues of their plans.
- *Ties:* when two buckets of equal priority both still have something due at the same stage and the payment does not cover both, the preview answers an `ask` item listing the tied targets and proposes nothing for them. The owner orders them (semi-automatic) and previews again.
- *Invariant 9:* asking is a deterministic outcome, never a random tie-break, so the same input gives the same proposal. Every proposal still goes through `AllocationEngine`, so lines and remainder sum exactly to the payment by the existing proof.
- *The command is unchanged:* `AllocatePayment` writes only the confirmed lines (B16).
- *Rejected:* an automatic write without a summary (DESIGN 1.6, rule 13).

**C16. Goal with a date: a bucket field and a computed forecast. (changes the spec)**
- *Target:* optional `targetMonth` on the bucket (`MapOptional`), set with `SetBucketGoal` (or cleared). It needs a limit in force today (`goal.limit_required`) and a month not before the current one (`goal.month_past`). The target amount is the limit, so a goal is "limit plus date" (4.6) without a second amount.
- *Computed, never stored:*
  - `requiredMonthly`: (limit minus `NetContributed`) divided by the months from the current one through the target, rounded up to the minor unit, never below zero;
  - `forecastMonth`: the first month in which `NetContributed` + `DueNow` + the plans' future accruals (pauses and the limit cap included, from today's definitions) reach the limit, or `null` when the plans never get there.
- *Invariant 6:* the goal date changes no accrual, so no past month can change, and it is not an `IDefinitionEntry`.
- *Rejected:* a `GoalChanged` journal entry. A new type touches the mapping, `Apply`, dependencies, reversal and the Journal for a value that no replayed figure depends on.

**C17. Backups and export.**
- *Phase 2 gets:*
  - `scripts/backup-local.ps1`: `mongodump` of the database into a dated folder outside the repository. It finds MongoDB Database Tools in their default folder or on PATH, keeps the last N backups, and has a `-Restore` mode with a confirmation.
  - GETTING-STARTED: how to run it from Windows Task Scheduler (2.4's "scheduled mongodump").
  - CSV export of every report (13).
- *Placed early (step 2):* it is cheap and protects the data you already keep in the app.
- *Deferred:* the full JSON export of an owner's data, to phase 6 with account deletion (2.5). Without an import it adds little to a dump, and the stored format is already documented and pinned.
- *Rejected:* a backup inside the Function App (a long-running job, rule 1).

**C18. CSV format.**
- *Built in the Web app* from the report DTOs: a rendering, no arithmetic. RFC 4180, UTF-8 with a BOM, one header row from the resource texts.
- *Amounts:*
  - without grouping and without the code;
  - a `currency` column beside each amount;
  - the owner's decimal separator;
  - fields separated by `;` when that separator is `,`, otherwise `,`. Excel in `pl-PL` then opens the file as columns.
- *Dates and months:* ISO (`yyyy-MM-dd`, `yyyy-MM`).
- *Rejected:* a server `?format=csv`, a second response format for the Api to pin.

**C19. Database-side journal paging and a type filter.**
- *Store:* `IBudgetStore` gains a paged read: filters, a cursor (the replay position already in `JournalCursor`, decision log) and a limit, as a range read on the `replay_order` index. The reversals of the page's entries come from a second read on `reversedEntryId` (a new index).
- *Type filter:* `GetJournal` gains an optional `types` filter (additive), which replaces the client-side switch.
- *Scope:* the journal page stops loading the whole journal. The state loader is unchanged.
- *Contract:* the 1a cursor was designed for this, so nothing changes for clients.
- *Agent:* `senior-implementer` (store contract and MongoDB query).
- *Rejected:* keeping it in memory. It works today, but it was planned since 1a, the cost grows with every entry, and it is the natural place for the type filter.

**C20. No new package.**
- MudBlazor stays on 9.13.0; 9.14.0 exists, and an upgrade would be its own decision.
- The Microsoft packages stay on the .NET 10 line.
- *Refined 7 Dec 2026* (ARCHITECTURE decision log): patch and minor updates of packages already in use are accepted through Dependabot, with CI green, the licence checked and, for MudBlazor, the UI check. Applied the same day: MongoDB.Driver 3.14.1, MudBlazor 9.14.0, xunit.v3 4.0.4, CsCheck 5.0.2. No new package and no major version still holds.

## Contradictions found, and how the plan resolves them

| # | Issue | Resolution |
|---|---|---|
| 1 | 4.2 and D13: "every amount in an entry is strictly positive"; an observed account balance can be zero. | C2: `BalanceObserved` records a state, not a movement: zero or above. Negative balances (overdraft) are deferred (Later). 4.2 worded. |
| 2 | 4.5: bulk pause with a shared `BatchId`; B15 already has `GroupId` for "entries of one user action". | C12: `GroupId` is the batch; no `BatchId` field. 4.5 updated. |
| 3 | Section 8 names "period snapshots" without a definition; read as stored month-end states, they are a stored projection (rule 6). | C9: not built; checkpoints in memory (C6); "closed month" recorded under Later. Section 8 updated. |
| 4 | 4.7: `RemainderPolicy` "per bucket or global". | C14: global only; per bucket deferred with its reason. |
| 5 | 4.7: "the system asks" against invariant 9 ("allocation is deterministic"). | C15: asking is a deterministic preview outcome, never a random tie-break. |
| 6 | Section 3: FX falls back to the newest stored rate when the source is down; for a past month end that would draw an invented value (13.4). | C5: historical lookups never use the newest-stored fallback; a date not known to be covered is fetched, otherwise a gap with `fx.rate_unavailable`. Section 3 worded. |
| 7 | DESIGN 8: the seventh navigation item is "decided when Investments arrives"; Reports arrives first. | C10: decided now (five bottom items with More). |
| 8 | 1a decision: bucket colours "wait for the charts" with no assignment rule; DESIGN 4 says "assigned in this order". | C11: active user buckets in creation order. |
| 9 | 4.8: an account "has a currency (or holds assets)"; assets belong to Investments. | C2: money kinds only in phase 2; asset-holding kinds join in phase 3 as additive members. |
| 10 | The overview total includes investment buckets at net invested; an account at a broker holds market value. | C4: reconciliation leaves investment buckets out until phase 3 and says so. |
| 11 | B19: "the overview gives figures, not percentages"; the allocation chart needs shares. | Shares are report figures in `Reports` (a decimal fraction, step 15); the overview is unchanged. |
| 12 | 13: every report exports to CSV; DESIGN 9: nothing is computed in the Web app. | C18: CSV renders the DTO's figures, no arithmetic. |
| 13 | 2.4: scheduled `mongodump` plus a JSON or CSV export from the app. | C17: backup script and CSV now; JSON export in phase 6. |
| 14 | 4.1: `Priority` "added in the phase that uses it"; 4.6: a goal is "limit + target date" with no shape. | C14 and C16: both optional bucket fields (`MapOptional`, no upcaster). |

## Assumptions

- Currencies stay PLN, EUR and USD; reconciliation and reports are per currency first, converted second (invariant 11).
- Reports are "as known today" (C6): a backdated entry changes past months' figures, and each report says so.
- A month end is the last day of the month in the owner's time zone; the current month's point is today.
- Frankfurter's time-series endpoint answers a range of business days with EUR as base; step 7 pins its shape with a recorded answer (tests never call the network).
- `Budget.Domain` stays pure; every new figure is a function of buckets, accounts, journal and today.
- Every new write is an `ILedgerCommand` (`JournalWriter` for entries, the ledger version for documents), answers 204 and joins `BudgetModelTests`.
- Every new error code gets a resource text and a `KnownCodes` entry in its step; parameters are dates, months, IDs, never amounts.

## Packages

Checked on NuGet on 6 Dec 2026 (`dotnet package search --exact-match`). Licences as recorded in `Directory.Packages.props`.

| Package | In use | Newest | Licence | Note |
|---|---|---|---|---|
| FluentResults | 4.0.0 | 4.0.0 | MIT | unchanged |
| Mediator.Abstractions / SourceGenerator | 3.0.2 | 3.0.2 | MIT | unchanged |
| FluentValidation | 12.2.0 | 12.2.0 | Apache-2.0 | unchanged |
| MongoDB.Driver | 3.14.0 | 3.14.1 | Apache-2.0 | patch exists; not needed, stays |
| MudBlazor | 9.13.0 | 9.14.0 | MIT | stays (C20); its charts are enough (C8) |
| Microsoft.Extensions.* | 10.0.15 | 10.0.15 on 10.x (11.0.0 exists) | MIT | stay on the .NET 10 line |
| xunit.v3 | 4.0.3 | 4.0.4 | Apache-2.0 | stays |
| Shouldly | 4.3.0 | 4.3.0 | BSD-3-Clause | unchanged |
| CsCheck | 5.0.1 | 5.0.2 | Apache-2.0 | stays |
| dotnet-stryker (tool) | 5.1.0 | 5.2.0 | Apache-2.0 | stays; an upgrade may be considered in step 24 |

**No new package is proposed.**

## API surface (target)

| Function | Route | Notes |
|---|---|---|
| `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount` | `POST /v1/accounts`, `POST /v1/accounts/{id}/rename`, `/archive`, `/unarchive` | `id`, `name`, `currency`, `kind`; as buckets |
| `GetAccounts` | `GET /v1/accounts?includeArchived=` | each with its latest balance and date |
| `RecordAccountBalances` | `POST /v1/accounts/balances` | `groupId?`, `occurredOn`, `lines [{ id, accountId, balance }]`, note |
| `GetReconciliation` | `GET /v1/reconciliation?asOf=` | per currency: buckets total, accounts, difference or reason, proposed adjustment (C4) |
| `GetMonthlyReport` | `GET /v1/reports/monthly?month=` | C7 |
| `GetNetWorthHistory` | `GET /v1/reports/net-worth?from=&to=` | month-end points per currency and converted (C5, C6) |
| `GetBucketHistory` | `GET /v1/reports/buckets/{id}/history?from=&to=` | month-end balance and the month's movements |
| `GetPlanVersusActual` | `GET /v1/reports/plan-versus-actual?from=&to=&bucketId=` | accrued and contributed per month, per bucket and per currency in total |
| `GetAllocationShares` | `GET /v1/reports/allocation` | each bucket converted and its share today |
| `PausePlans`, `ChangePlanPauses` | `POST /v1/plans/pauses`, `POST /v1/plans/pauses/changes` | C12 |
| `SetBucketPriority`, `SetBucketGoal` | `POST /v1/buckets/{id}/priority`, `POST /v1/buckets/{id}/goal` | C14, C16 |
| `PreviewAllocation` (changed) | as in 1b | line kind `LoansOfBucket` (C13); `mode` (`Manual` default, `Automatic`) and the `ask` item (C15) |
| `SaveOwnerSettings` (changed) | `PUT /v1/settings` | optional `remainderPolicy`, default `Ask` |
| `GetJournal` (changed) | as in 1a | optional `types`; database-side paging (C19) |
| `GetBudgetOverview`, `GetBuckets`, `GetPlan` (changed) | as before | `priority`, `goal` (`targetMonth`, `requiredMonthly`, `forecastMonth`); `PlanVersionDto.supersededInSameMonth` |

Every addition to V1 is additive: new properties go last, with a default or as `required` init properties (B18, step 13 convention). New enum members: `JournalEntryType.BalanceObserved`, `AllocationLineKind.LoansOfBucket`.

New error codes (each with a resource text):

| Code | Kind | Parameters |
|---|---|---|
| `account.not_found` | 404 | |
| `account.id_reused` | 409 | |
| `account.name_taken` | 422 | |
| `account.archived` | 422 | |
| `account.not_empty` | 422 | |
| `account.currency_mismatch` | 422 | |
| `reconciliation.balance_missing` | (reason in a 200 answer, not an error) | none; the accounts without a balance are the rows with `balance` null (step 4) |
| `reconciliation.no_accounts` | (reason in a 200 answer, not an error; step 4) | |
| `report.month_in_future` | 422 | |
| `goal.limit_required` | 422 | |
| `goal.month_past` | 422 | |

Reused: `plan.past_period_changed`, `plan.pause_overlaps`, `plan.not_found`, `plan.ended`, `plan.pause_not_found`, `plan.months_invalid` and `bucket.archived`, each with a `planId` parameter when one line of a bulk pause command causes it (step 10); `fx.rate_unavailable`, `bucket.insufficient_funds`, `entry.*`, `validation.failed`.

## Rules for every step

- Branch `stage-2/NN-short-name` from an up-to-date `main`; one conventional commit per step.
- Show the step's plan in a few lines, with a recommendation wherever there is a trade-off, then do it. Wait for the developer only when a decision changes stored data, a contract's meaning or a visible design rule, or adds a package.
- Tests first: domain test, domain code, handler, function, UI.
  - Property tests for every new invariant or calculation.
  - A new Budget command joins `BudgetModelTests` and its coverage check (accepted and rejected somewhere).
  - A new entry type gets its stable name in `BudgetMongoMapping.JournalEntryTypes`, a case in `BudgetState.Apply`, `JournalEntryDependencies`, `ReverseEntry`'s list and the journal mapping and filter, and a raw-BSON test.
  - Every new stored shape gets a raw-BSON test, and a test that 1a and 1b documents still read unchanged.
  - Web logic in plain classes with tests in `FinTrack.Web.Tests`.
- Then 3 to 5 hand mutations, each compiling and each caught; report equivalent mutants honestly. Afterwards `dotnet build --no-incremental`.
- Build Debug and Release with 0 warnings; `dotnet test` (Release, as CI runs it); the model test once with `CsCheck_Time=20` in a step that changes Budget.
- End to end with `pwsh scripts/run-local.ps1` against `Mongo__DatabaseName=fintrack_e2e_<step>`, offline rates where they do not matter (`FxRates__BaseAddress=http://127.0.0.1:9/`, `FxRates__Timeout=00:00:02`). Drop the database afterwards and never touch `fintrack`. Check ports 7071, 5180 and 10000 are free (Rider's Azurite on 10000 is reused, never stopped).
- UI at 360 and 1280 px, light and dark (`node scripts/dev/screenshot.mjs`).
- Edited files LF (`git ls-files --eol`), `git diff --check main` clean, no new characters above U+007F unless deliberate (compare with `git show main:<file>`).
- Tick the step with a "Result" note: what was verified and what was not. Update ARCHITECTURE (with its decision log), CLAUDE.md, `docs/CONVENTIONS.md` and DESIGN when a decision changes.
- **No commit or push before the developer's review.** Then commit, push, open the PR, wait for green CI, merge with a merge commit, delete the branch on GitHub and locally, pull `main`, confirm CI on `main`. Stop after each step.
- After each step `code-reviewer`; CHANGES REQUIRED goes back to the same agent (follow-ups with `SendMessage`), with at most 2 rounds before asking the developer.

## Steps

Complexity: **C** complex, **M** moderate, **R** routine.

### Stage 2a: reconcile and report

### [x] Step 1. Record the phase 2 decisions; fix the run script (R)
- **Goal:** spec, rules and design guide match what will be built; `run-local.ps1` no longer races.
- **What we do:**
  - Commit this plan as approved.
  - Append to stage-1b-plan.md step 20's "Not verified" line: "*Merged as PR #64 (`c685928`); CI green on the pull request and on `main` (3090 tests, 3 explicit skipped).*"
  - ARCHITECTURE: section 3 (historical rates, C5), 4.1 (`Priority`, goal), 4.2 (`BalanceObserved`, contradiction 1), 4.5 (C12), 4.6 (C16), 4.7 (C13 to C15), 4.8 (C2 to C4), 8 (C1, C9; the current phase), 13 (C6, C7, C18), and decision-log rows for C1 to C20.
  - DESIGN: 4 (C11), 8 (C10, Reports, Accounts tab, Reconcile), 12 (C8, CSV).
  - CLAUDE.md: current phase and conventions (accounts, reports, the More navigation).
  - Script: `run-local.ps1` builds the Api, then the Web app (not the whole solution, which would also compile every test project), then starts the Api and the Web app with `dotnet run --no-build`, so the two never compile the kernel at the same time (CS2012).
- **Done when:**
  - every contradiction row is reflected;
  - the script starts both twice in a row without CS2012, and Ctrl+C frees the ports;
  - build and tests unchanged.
- **Depends on:** approval. **Risks:** `--no-build` with the Functions SDK's run target; if it misbehaves, keep `dotnet run` for the Api and build first. **Agent:** orchestrator (script edit reviewed by `code-reviewer`).
- **Result:**
  - **Docs:** this plan committed as approved (6 Dec 2026, every decision as written); step 20's merge note in stage-1b-plan.md. ARCHITECTURE: 2.2 (`budget_accounts`), 2.4 (C17), 2.6 (phase 2 read contracts), 3 (historical rates, C5), 4.1 (`priority`, `targetMonth`), 4.2 (`BalanceObserved`, the zero exception), 4.4 (C13), 4.5 (C12), 4.6 (C16), 4.7 (C14, C15), 4.8 (C2 to C4), 8 (phase 2 row, Later row), 13 (C6, C7, C18), decision-log rows C1 to C20. DESIGN: 4 (C11), 8 (C10), 12 (C8, CSV). CLAUDE.md: current phase, accounts and reports conventions, navigation and charts, the run command. Every contradiction row reflected.
  - **Script:** `run-local.ps1` builds the Api, then the Web app (`dotnet build -v q`; a failed build exits 1, `finally` stops what was started), then starts both with `dotnet run --no-build`. Deviation from the text first written here: two project builds instead of the solution, which would also compile every test project.
  - **Found in review** (approved with nits; all fixed here): the 7-day coverage rule as first worded could use an older stored rate when newer ones were published (C5 and section 3 reworded; the exact rule is settled with the developer in step 7); a decrease proposed on an empty `Unallocated` would be refused (C4 and 4.8: preselected only when it holds enough); negative account balances and the closed month listed under Later in section 8; the tie of C15 is "something due at the same stage", not room under the limit; the goal's required amount is never below zero; DESIGN 8's first navigation line points to the phase 2 bullet. Left for their steps: `PUT /v1/settings` "saves all three" (step 19 adds `remainderPolicy`).
  - **Verified:** `run-local.ps1` end to end twice against `fintrack_e2e_2_step01` with offline rates: both times the Api health check 200 and the Web app 200, no CS2012, ports 7071 and 5180 free afterwards (Azurite was started and stopped by the script; port 10000 free); one more run was cut by a `^C` from the test harness while it built (the Api then built cleanly on its own); the throwaway database dropped, `fintrack` untouched. Release build 0 warnings; `dotnet test` (Release) 3090, 3087 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); the script on a machine without an earlier build (each run here rebuilt incrementally). *Merged as PR #65 (`e214b52`); CI green on the pull request and on `main` (3090 tests, 3 explicit skipped).*

### [x] Step 2. Backup script (R)
- **Goal:** the data you keep is protected now (C17).
- **What we do:**
  - `scripts/backup-local.ps1`: dump into `<folder>\yyyy-MM-dd_HHmm`; finds the Database Tools in `C:\Program Files\MongoDB\Tools\*\bin` or on PATH; keeps the newest N; `-Restore <folder>` with a confirmation naming the database. It refuses a folder inside the repository and is safe for any database name (default `fintrack`).
  - GETTING-STARTED "Backups" rewritten, including scheduling with Task Scheduler; LOCAL-SETUP mentions the tools.
  - A Pester-free check script is not added; verified by hand.
- **Done when:** a dump and a restore of a throwaway database round-trip: document counts equal, and a `Decimal128` amount keeps its scale.
- **Depends on:** 1. **Risks:** restoring over the real database by mistake; the script never defaults `-Restore` to `fintrack` without the confirmation. **Agent:** `implementer` (the script, the module and the check line); the docs and the hand verification by the orchestrator.
- **Decided with the developer before the step (6 Dec 2026):** scheduling is documented only (a `Register-ScheduledTask` example and the Task Scheduler window); the script never registers a task. The backup never needs the app stopped (several owners later), and a restore is side by side by default. Recommended and taken:
  - *Destination:* `-Destination`, else the environment variable `FINTRACK_BACKUP_DIR`, else exit 1. The folder must exist (never created, so a typo or a missing drive fails); refused inside the repository, compared by whole path segments.
  - *Backup:* `mongodump --db <name>` into `<destination>\yyyy-MM-dd_HHmm.partial` (local time), then a marker `fintrack-backup.json` (database, time, tool version; never the URI), then the rename to `yyyy-MM-dd_HHmm`. An existing folder of the same minute: exit 1, nothing written. A failed attempt removes its own `.partial` folder.
  - *Consistency without stopping the app (rule 7's version check):* every `*_ledger_heads` document (owner and version) is read with mongosh before and after the dump; any change means a commit landed during the dump, so the attempt is deleted and repeated after 2 s, then after 5 s (at most 3 attempts), then exit 1. Every owner write is one ledger commit that raises a `LedgerHead.Version`; the only writes outside one are the outbox dispatcher's status (a repeat delivery at worst; handlers are idempotent) and the shared `ref_` rate cache.
  - *Retention:* `-Keep`, default 10, 1 to 1000, run only after a successful backup. Deleted only: folders (not links) directly in the destination, named `^\d{4}-\d{2}-\d{2}_\d{4}$` and parsing as a date, with a marker of the same database, beyond the newest `-Keep` by name; before each delete the parent is checked to be the destination. Files and anything else are never touched.
  - *Restore:* `-Restore <folder>` reads the source database from the folder's single database subfolder (a hand-made dump without a marker is accepted). By default it restores into a new database `<source>_restored_<yyyy-MM-dd_HHmm>` (the backup's time) and touches nothing else; it refuses an existing one. `-TargetDatabase` names another target; an existing target is replaced completely (dropped with mongosh, then restored, so no collection newer than the backup survives, unlike `mongorestore --drop`), only after the target's name is typed exactly, and refused while the Api answers on port 7071. No `-Force`; a run without a console cannot confirm and is refused.
  - *Names and connection:* database names match `^[A-Za-z0-9_-]{1,63}$` (safe inside a mongosh command); `-Uri`, default `mongodb://localhost:27017/?replicaSet=rs0`, never printed with credentials (`Get-SafeUri`, moved into `FinTrack.Tools.psm1`).
  - *Tools:* `Find-Tool` learns `mongodump` and `mongorestore` (PATH, then the newest `Tools\<n>\bin`); `-ToolsDirectory` looks only there; a missing tool exits 1 with the folders searched and https://www.mongodb.com/try/download/database-tools. mongosh as `check-prereqs.ps1` finds it.
  - *Exit codes and log:* 0 on success; 1 on any failure, refusal or declined confirmation; `$LASTEXITCODE` read right after each native call. One line per run appended to `<destination>\backup-local.log` (time, mode, database, result; no URI).
  - *check-prereqs.ps1:* an INFO line for the Database Tools, never required.
  - *Not here:* restoring one owner's data alone (needs a per-owner export and import; to be decided with phase 6's export); cloud backups (phase 6).
- **Result:**
  - **Script:** `scripts/backup-local.ps1` as decided above, in two modes (parameter sets Backup and Restore; `-Database` and `-Keep` are backup-only). PowerShell 7.2 or later (`#Requires`; before 7.2 a native tool's stderr stops a script that sets `$ErrorActionPreference = 'Stop'`). Paths resolve against PowerShell's current location, once, and that one value is checked and used. mongosh probes add `serverSelectionTimeoutMS=5000`; mongodump and mongorestore use `-Uri` as given. `admin`, `local` and `config` are refused. A database without ledger heads is backed up without the version check (nothing to compare). The confirmation is `Read-Host` in a console: redirected input and `-NonInteractive` are refused (a pipe would act as the `-Force` the script does not have); an empty answer is a mismatch. An unfinished `.partial` folder from an interrupted run is reported, never deleted. A failed mongorestore says whether the target was dropped and is now empty or incomplete. Decided during the step: a retention failure keeps the finished backup, logs it as ok with the reason, and still exits 1, so a scheduled task shows it. `FinTrack.Tools.psm1`: `Find-Tool` finds `mongodump` and `mongorestore` (PATH, then the newest `MongoDB\Tools\<n>\bin`); `Get-SafeUri` moved here from `check-prereqs.ps1`, which gained an INFO line for the Database Tools.
  - **Docs:** GETTING-STARTED "Backups" rewritten (back up, schedule with `Register-ScheduledTask` or the Task Scheduler window, restore side by side or in place; nothing about a JSON export) and "Not there yet"; LOCAL-SETUP (the tools in the table, Windows step 8, "Where data lives"); README; CLAUDE.md (layout line, Commands). ARCHITECTURE and DESIGN unchanged: no decision changed (2.4 already names the script).
  - **Found in review** (approved with nits; all fixed here except the last three NITs): `#Requires 7.0` while the native calls need 7.2; relative paths checked against PowerShell's location but used against the process's working directory; a piped name could confirm an in-place restore; a failed restore after the drop did not say the target is empty; the scheduling example skipped runs on battery (now `-AllowStartIfOnBatteries -DontStopIfGoingOnBatteries` and the *Conditions* tab); NITs: `-Keep` accepted in restore mode, the log wording, system database names, stale `.partial` folders, the text-only repository check (now in the help). Left as they are: `Get-SafeUri` does not mask a password with an unencoded `/` (such a URI is invalid anyway), `-Uri` with a password is visible on the tools' command lines (a tools `--config` file when Atlas comes, phase 6), and the port-7071 guard knows only the local Api. Second review: approved; its two NITs fixed (a stale `.partial` is also named in the log line, checked by one run; README says PowerShell 7.2 or later).
  - **Verified** (a hand harness, 35 checks, all passing; data made through the Api with `run-local.ps1` against `fintrack_e2e_2_step02`, offline rates: settings, a bucket, a deposit of 50.00 PLN; seeded twice, once per harness generation):
    - round trip: backup, then restore into `fintrack_e2e_2_step02_restored`: per-collection counts equal (7 collections, empty ones included) and the deposit's amount `Decimal128("50.00")`; the original untouched; the default target `<db>_restored_<time>` created, and refused when it exists;
    - in place: a piped name is refused by the script and changes nothing; on a temporary copy with only that refusal removed (deleted afterwards), a wrong, an uppercase and an empty answer, `-NonInteractive`, and a listener on port 7071 each exit 1 and change nothing, and the exact name replaces the database completely (a collection added after the backup is gone);
    - retention with `-Keep 3` over five older backups and five decoys (`notes`, `2026-01-01_1200-copy`, a folder without a marker, a file with a backup's name, another database's backup, and `2026-13-01_0100`): exactly the three newest backups of the database kept, every decoy and the log left;
    - refused with exit 1: a destination inside the repository and the repository itself (a sibling folder starting with the repository's name is accepted), a missing destination (not created), no destination, a wrong tools folder (the message has the download link), a wrong URI, a missing database, a bad name, `admin` as a source and `local` as a target; no `.partial` folder left; a password in the URI is neither printed nor logged;
    - a relative `-Destination` and a relative `-Restore` after `Set-Location` use the folder PowerShell shows; a stale `.partial` folder is named in the output and kept;
    - consistency: commits running through all attempts end with exit 1 ("kept changing") and no folder; commits that stop give one retry, then a backup.
  - **Mutations,** each caught by the harness: the retention name filter removed (1 failure), the repository check as a bare prefix (1), a case-insensitive confirmation (4), `Stop-Run` exiting 0 (15), the version comparison always equal (2), no drop before an in-place restore (2), redirected input accepted (6). The script restored afterwards (hash compared).
  - **Builds and tests:** Debug and Release 0 warnings; `dotnet test` (Release) 3090, 3087 passed, 3 explicit skipped. The app stopped both times with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards. Every `fintrack_e2e_2_step02*` database dropped and the scratch backups deleted; `fintrack` never read, dumped, restored or dropped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); a real scheduled run from Task Scheduler (the documented action, trigger and settings were built with their cmdlets, but no task was registered on this machine); the confirmation typed at a real console with the real script (it refuses every input a harness can send; the same code ran on the copy); Linux and macOS; PowerShell 7.0 and 7.1 (the reason for 7.2 is from the review, not reproduced); a mongosh installed as a `.cmd`; a retention failure (the branch is read, not run). *Merged as PR #66 (`05b2ef7`); CI green on the pull request and on `main` (3090 tests, 3 explicit skipped).*

### [x] Step 3. Slice: accounts and recorded balances, back end (C)
- **Goal:** accounts exist and their balances are recorded and corrected like any entry (C2, C3).
- **What we do (tests first):**
  - Domain: `Account` (create, rename, archive with `account.not_empty`, unarchive; name rules as buckets); `BalanceObserved` (zero or above, the account's currency: `account.currency_mismatch`); `BudgetState` records observations per account, with `AccountBalanceOn(accountId, day)`.
  - Storage: `budget_accounts` with its mapping, indexes and `AddLedgerDocuments`; the new type's stable name; raw-BSON tests of both shapes; 1b documents read unchanged; the snapshot gains accounts (`BudgetStateLoader`: version, settings, buckets, accounts, journal, version).
  - Commands: `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount`, `RecordAccountBalances` (`JournalWriter`, group, repeats); `GetAccounts`.
  - Journal: `BalanceObserved` rows with `accountId` (additive) and the balance in `amount`; `ReverseEntry` refuses an archived account (`account.archived`).
  - Functions, and the model test (every new command, accepted and rejected).
- **Done when:** a balance is recorded, reversed, recorded again; the latest by date wins; an account with a non-zero balance cannot be archived; owner isolation tested.
- **Depends on:** 1. **Risks:** the state loader's consistency read must include the new collection (decision log, step 7 of 1a). **Agent:** `budget-ledger`.
- **Decided with the developer before the step (6 Dec 2026).** Recommended and taken:
  - *Account:* `{ _id, ownerId, schemaVersion: 1, version, createdAt, updatedAt, name, currency, kind, status }`, every element required. Currency and kind are fixed at creation; only the name changes. A repeated create compares name (exact), currency and kind: the same writes nothing, different is `account.id_reused` (409). Name rules and `account.name_taken` as for buckets (active accounts, without case, NFC). Renaming an archived account: `account.archived`. Unarchive as for buckets (`account.name_taken` when an active account now has its name; an active account unchanged). Archiving an archived account writes nothing.
  - *Archive:* by `AccountBalanceOn(id, today)`, reversed observations left out; non-zero is `account.not_empty`. When the latest observation is reversed and an earlier non-zero one becomes the latest, archiving is refused (4.8: "its balance today"). Without settings (no "today"): `settings.not_found`, as `ArchiveBucket`.
  - *Archived and unknown accounts:* recording a balance for an archived account and reversing an observation of one are `account.archived`, so an archived account's balance stays zero or absent; an unknown or another owner's account is `account.not_found` (404).
  - *RecordAccountBalances:* `occurredOn`, `groupId?`, note, tags, `lines [{ id, accountId, balance }]`, through `JournalWriter` unchanged (no buckets drafted, so no `Unallocated`; the repeat check over the whole group as B15: a different content is `entry.id_reused`; one commit). `BalanceObserved` moves no money, so invariants 1 and 4 hold trivially in the writer's replay, and it is not an `IDefinitionEntry`, so invariant 6 is not checked. Validator: at least one line; line IDs distinct and distinct from `groupId`; `groupId` required with several lines; balance zero or above; the same account twice is `validation.failed` at `lines`, rule `DistinctAccounts` (no new error code: "the later wins" would depend on the client IDs' order within one commit). A date after today is `entry.date_in_future`.
  - *State:* `BudgetState` keeps each account's effective observations in replay order; `AccountBalanceOn(accountId, day)` is the last one dated on or before the day. `Replay`'s signature is unchanged (observations are keyed by `AccountId`).
  - *Journal:* rows gain `accountId` (last, `Guid? = null`) and carry the balance in `amount`; the DTO's "amounts above zero" wording gets the zero exception. The bucket filter leaves `BalanceObserved` and its reversals out. No `accountId` filter now (additive later; step 22's `types` filter finds these rows).
  - *GetAccounts:* active only, `includeArchived` on request, oldest first; each `AccountDto` has `latestBalance` and `latestBalanceOn` (null without an observation). Without settings the list answers with null balances (nothing can be observed before settings exist). `AccountKind` copied in Contracts and guarded.
  - *Indexes:* none on `budget_accounts`, copying `budget_buckets` exactly: its only index is the partial unique one for `Unallocated`, and names are checked in the domain under the ledger version. Every write to `budget_accounts` is an `ILedger` commit, so the backup script's version check stays valid.
  - *Web:* only the resource texts the guard tests require (the `account.*` error texts, `Journal.Type.BalanceObserved`, `Journal.TheType.BalanceObserved`); the row and the pages come in step 5.
- **Result:**
  - **Built** as decided above. Domain: `Account`, `AccountId`, `AccountKind` (`Bank`, `Cash`, `Other`), `AccountStatus`, `BalanceObserved`, six `account.*` codes; `BudgetState` keeps the effective observations in replay order (`AccountBalanceOn`, `ObservedBalance`). Application: `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount`, `RecordAccountBalances` (through `JournalWriter`), `GetAccounts`; `BudgetSnapshot.Accounts` and `FindAccount`; the touch points of a new entry type (`JournalEntryDependencies`, `ReverseEntry` with `account.archived`, `JournalContractMapping`, the journal's bucket, loan and plan filters). Infrastructure: `budget_accounts` (strict mapping, every element required, no index), the stable name `BalanceObserved`, three validators in `AddBudget`. Contracts V1: `Accounts` (`AccountDto` with `latestBalance` and `latestBalanceOn`, the enum copies, `GetAccounts`, the request bodies); `JournalEntryDto.AccountId` last; `JournalEntryType.BalanceObserved` last. Six functions under `v1/accounts`. Web: only the resource texts.
  - **Settled during the step** (doubts raised by the implementer, approved in review): a negative balance is `validation.failed`, rule `NotNegative` (at `lines[i].balance`; the domain factory reports it at `balance` as a backstop), recorded in ARCHITECTURE 4.2; failure order of `RecordAccountBalances`: `settings.not_found`, `account.not_found`, the repeat check, `account.archived` (first failing line), then each entry's own rules (`account.currency_mismatch`, `entry.date_in_future`), so a repeat of a stored observation after its account was archived writes nothing and succeeds, as for every `JournalWriter` command; account names reuse the bucket name rule; the model test draws `CreateAccount` or `RecordAccountBalances` more often so accounts exist in most histories.
  - **Found in review** (approved with nits): the required-element test of `budget_accounts` now also removes `updatedAt` and `version` (`ownerId` cannot be tested that way: the owner-filtered read then finds nothing); ARCHITECTURE 4.2 names the code for a negative balance; `GetJournal`'s `bucketId` doc says an observation never touches a bucket. Left as they are: the observation's failing-read tests accept any exception, as the twelve existing journal storage tests do (the driver wraps a failure inside a journal subtype in varying exception types); until step 5 the Web Journal shows an observation made through the Api as a money row with no bucket (step 5 adds its line and "No money moved").
  - **Verified:** tests first (domain, handler, function), including CsCheck properties of `AccountBalanceOn` (latest by date, the later in replay order on one day, reversals left out), owner isolation (another owner's account is `account.not_found`; `GetAccounts` empty for them; `budget_accounts` compared raw), raw-BSON tests of both shapes, 1a and 1b documents read unchanged, the loader re-reading when an account is committed between its reads; the model test with all five new commands accepted and rejected, once with `CsCheck_Time=20`. Hand mutations, each caught: `AccountBalanceOn` with `<` instead of `<=` (2 tests), archiving accepting a positive balance (1), `ReverseEntry` ignoring the archived account (1 dedicated test), `DistinctAccounts` comparing line IDs (1 dedicated), the journal row without `accountId` (1 dedicated); restoring the files kept their old time stamps, so the Domain build stayed stale after the second mutation and two archive tests also failed in the last three runs; each was still caught by its own test, and `dotnet build --no-incremental` followed. End to end with `run-local.ps1` against `fintrack_e2e_2_step03`, offline rates (49 checks through the Api, run twice: the first run's checks misread `application/problem+json` bodies, every status was right): create and its repeats (`account.id_reused`), `account.name_taken` ignoring case; record, reverse, record again; the later date wins over a backdated one; the later of one day wins; archive refused at 100.00 (`account.not_empty`) and accepted at 0.00; recording, reversing and renaming on the archived account refused (`account.archived`); unarchive and rename; two accounts in one group, its repeat writing nothing and a changed repeat `entry.id_reused`; `DistinctAccounts`, a missing group, `account.currency_mismatch`, `account.not_found`, `entry.date_in_future`, a negative balance; the Journal rows (`accountId`, balance in `amount`, no bucket, the reversed one named, the group) and the bucket filter leaving them out; in MongoDB the stored account and `BalanceObserved` shapes and only the `_id_` index on `budget_accounts`. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3269, 3266 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); the end-to-end list check ran against a database that already held the first run's two accounts, so it saw four (order and balances right; the count check failed for that reason only); Stryker (step 24). *Merged as PR #67 (`0146bab`); CI green on the pull request and on `main` (3269 tests, 3 explicit skipped).*

### [x] Step 4. Reconciliation query (M)
- **Goal:** the difference per currency, and the proposed adjustment (C4).
- **What we do (tests first):**
  - The state as of a day (journal entries dated on or before it, through `BudgetState.Replay`; Application helper on `BudgetSnapshot`).
  - `GetReconciliation(asOf?)` with `ReconciliationDto` per currency: `bucketsAvailable`, `accounts [{ accountId, balance?, observedOn? }]`, `difference?`, `reason?`, `mixedDates`, `proposedAdjustment { unallocated, amount, direction }?`. Every field documented.
  - Investment buckets left out; archived accounts left out (refined below: counted on a past day when they held money then).
  - Function `GET /v1/reconciliation`.
- **Done when:**
  - figures equal a hand computation in tests with loans into buckets and to the outside (C4's reason for `Available`);
  - a missing balance gives the reason and no difference;
  - a property test: difference zero after the proposed adjustment is written.
- **Depends on:** 3. **Agent:** `implementer`.
- **Decided with the developer before the step (6 Dec 2026).** Recommended and taken:
  - *As of a day, as known today (C6):* the state on `asOf` replays the entries dated on or before it plus every reversal, whatever the reversal's date, through `BudgetState.Replay` unchanged (Application helper `BudgetSnapshot.StateOn(asOf)`). A reversal dated after `asOf` of an entry dated before it therefore applies: the entry counts as if it never happened (4.2), as `AccountBalanceOn` already treats reversed observations and as step 6's checkpoints will. Pinned by a test.
  - *`asOf`:* default today (owner's time zone). After today: refused with the existing `entry.date_in_future` (422; its text fits), no new code; never clamped. Before the first entry: an ordinary answer (zero buckets side; accounts without an observation give `reconciliation.balance_missing`). Without settings: `settings.not_found` (today is needed).
  - *Who counts (C4 refined, ARCHITECTURE 4.8 and the decision log updated):* "active" is the status today, so a bucket or account archived after a past `asOf` could have held money then. Savings buckets (`Unallocated` included) and accounts that are active count; archived ones count only when they held a non-zero amount on `asOf` (`Available`, or the account's balance on `asOf`); an archived account never gives `balance_missing`. For `asOf` = today this equals C4 as written: archiving needs zero (invariant 8, `account.not_empty`) and nothing moves money into an archived bucket or account afterwards. Investment buckets never count.
  - *Rows:* one per currency of the counted buckets and accounts, ordered by currency code. Accounts but no bucket: buckets side zero, difference = the accounts, proposed increase of `Unallocated`. Buckets but no counted account: new reason `reconciliation.no_accounts`, no difference, no proposal (otherwise the proposal would empty the currency).
  - *Reason:* a code string, like `ReportingTotalDto.UnavailableReason`: `reconciliation.balance_missing` or `reconciliation.no_accounts`. The accounts without a balance are named by their rows (`balance` null); the error-code table updated. Both codes get resource texts (guard test).
  - *Proposal:* dated `asOf` (stated in the DTO docs), the absolute difference, `Increase` when the accounts hold more; none when the difference is zero. `unallocated` is the currency code (as `AddAdjustment`'s field; the bucket is created on demand when confirmed), null when no bucket is preselected. A decrease is preselected only when `AddAdjustment` dated `asOf` would pass invariant 1: a trial replay with the decrease as the last entry of its day leaves `Unallocated` at zero or above at every point from `asOf` on (stricter than its balance on `asOf` when it dips later). A decrease of exactly what it holds is proposed.
  - *Property test (CsCheck, `InMemoryBudget` and the real handlers):* histories in two currencies with opening balances, deposits, spends, transfers, borrows into a bucket and to the outside, repayments, observations and reversals, and a random `asOf`; a preselected proposal written through the real `AddAdjustment` dated `asOf` succeeds and the difference becomes zero; a decrease not preselected is refused there with `bucket.insufficient_funds`.
  - *Unchanged:* the state builder and the write path, so the model test is not run with `CsCheck_Time=20`. Scenario row 9 reworded (Unallocated (PLN) holds nothing there, so no bucket is preselected).
- **Result:**
  - **Built** as decided above. Application: `BudgetSnapshot.StateOn(asOf)` (not cached), `GetReconciliationHandler`; Domain: the codes `reconciliation.balance_missing` and `reconciliation.no_accounts`; Contracts V1 `Reconciliation` (`GetReconciliation`, `ReconciliationDto`, `ReconciliationAccountDto`, `ProposedAdjustmentDto` with `V1.Journal.AdjustmentDirection`; every field documented); the function `GET /v1/reconciliation?asOf=` (`RequestValues.QueryDate`: an unreadable day is `validation.failed`, rule `QueryFormat`, at `asOf`). Web: only the two reason texts (`ErrorTextTests`).
  - **Settled during the step** (raised by the implementer, checked in review): the trial uses the writer's own checks of one full replay (`FirstOverdraft` and `FirstOverRepayment` null), so a preselected decrease is accepted and one not preselected is refused with `bucket.insufficient_funds`, also when `Unallocated` does not exist yet (the property test confirms both). The trial entry is recorded now; one sharing `RecordedAt` with an earlier entry of the day sorts by ID, as the real write does, which can only make the trial stricter (the property test advances its clock before each read). `mixedDates` is computed over the counted accounts with a balance, also when a reason is set. An active `Unallocated` holding nothing makes a row (with `no_accounts` when the currency has no account), as the rule says. Counted archived accounts are listed with the active ones, by creation.
  - **Found in review** (approved with nits; fixed here): the bucket filter was not pinned by a test (two handler tests added: an archived empty bucket gives no row; an empty active `Unallocated` gives a `no_accounts` row; each caught its mutation); the proposal's doc gave only the `no_accounts` reason; the "What we do" bullet on archived accounts now points to the refinement. Left for step 5: the answer does not repeat `asOf`, so the Web app sends `asOf` explicitly and confirms the adjustment with that same day; whether to hide a `no_accounts` row whose buckets side is zero (an `Unallocated` cannot be archived, so such a row stays).
  - **Verified:** tests first (helper, handler, function): figures equal a hand computation in two currencies with a borrow into a bucket, one to the outside, a repayment and an adjustment (`NetContributed` would give other figures); a reversal dated after `asOf` applies; a missing balance gives the reason, no difference and no proposal; archived buckets and accounts on past days; the proposal cases (zero, increase, exact decrease, decrease too large, `Unallocated` dipping later, none yet); `entry.date_in_future`, `settings.not_found`; owner isolation through the Api (both owners both ways; the Application fakes hold one owner). CsCheck property: random histories in two currencies through the real handlers; a preselected proposal written by the real `AddAdjustment` dated `asOf` leaves difference zero, a decrease not preselected is refused there; also run with `CsCheck_Time=20`. Hand mutations, each compiling and caught by the Application tests: `StateOn` with `<` (10 failures), `StateOn` without later reversals (2), investment buckets counted (1), `mixedDates` true with one date (4), the trial dated today instead of `asOf` (2); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. End to end with `run-local.ps1` against `fintrack_e2e_2_step04`, offline rates, 58 checks through the Api (the first run had two failing setup checks of the script, an investment bucket without a profile; rerun on a dropped database, all passing): no balances (reason, rows EUR, PLN, USD); buckets side by `Available` with a borrow into a bucket, one to the outside and a repayment, an investment bucket of 1000.00 left out; Spare without a balance (reason, row without balance), then recorded; mixed dates; EUR +5.00 and PLN +20.00 increases and USD with accounts but no bucket, each confirmed through `AddAdjustment` as proposed, then difference zero; a decrease of 50.00 above `Unallocated` (no bucket preselected, and that adjustment refused with `bucket.insufficient_funds`), then an exact decrease preselected and confirmed; an archived account left out today and counted on a past day with 200.00; an archived bucket counted on a past day; a deposit reversed today left out of a past day; a future and an unreadable `asOf`. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3319, 3316 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); the model test with `CsCheck_Time=20` (not run: the state builder and the write path are unchanged); Stryker (step 24). *Merged as PR #68 (`7ca8751`); CI green on the pull request and on `main` (3319 tests, 3 explicit skipped).*

### [x] Step 5. Web: Accounts and Reconcile (C)
- **Goal:** the monthly routine works in the browser.
- **What we do:**
  - Buckets page gains the Accounts tab (list, create, rename, archive, unarchive).
  - *Record balances*: one form for the active accounts of a day, with a summary.
  - `/reconcile` page: per currency the two sums, the accounts with their dates, the difference or why it is missing, and *Resolve with an adjustment*, which opens the adjustment form prefilled (bucket choosable, note "Reconciliation on <date>").
  - The Journal shows `BalanceObserved` ("No money moved", account and balance).
  - A *Reconcile* link on the Overview; resource texts; form, view and client tests.
- **Done when:** the scenario rows 8 to 10 work through the UI; checked at 360 and 1280, light and dark.
- **Depends on:** 4. **Agent:** `frontend-implementer`.
- **Decided with the developer before the step (6 Dec 2026).** No back-end change. Recommended and taken:
  - *Accounts tab:* `BucketsPage` gets tabs "Buckets | Accounts"; the tab is in the address (`/buckets?tab=accounts`), so links back land on it. The tab lists the accounts oldest first (name, currency, kind, latest balance and its date, or "No balance yet"), a table on wide screens and cards on phones, its own "Show archived" switch, *New account*, *Record balances* and *Reconcile*, and an empty state with the first action. Create and rename in one dialog (name, currency, kind; currency and kind only at creation).
  - *Archive and unarchive:* a confirmation dialog, as for buckets (DESIGN 9), naming the account and its latest balance. With a latest balance other than zero the dialog shows the `account.not_empty` text and confirm is disabled before sending; the server stays the authority.
  - *Record balances* (`/accounts/balances`, a page: many lines do not fit a dialog at 360 px): one line per active account, a blank line is "not recorded" and left out of the command, `0,00` is an explicit zero; at least one line (`input.balances_empty`, new Web code with a text); each line read with `MoneyInput.Parse` in the account's currency, the last balance and its date as a hint. The day defaults to today, any past day can be picked, never after today. The summary shows the day, each recorded line, the note, and "Not recorded: <names>" (those accounts will block the reconciliation of their currency). One ID per line and one `groupId` per form, made when the form opens, so a double submit writes once. After saving: a snackbar with *Reconcile* to `/reconcile?asOf=<that day>`.
  - *`/reconcile`:* the day is in the address (`?asOf=yyyy-MM-dd`), a date picker defaulting to today, never after today; the page always sends `asOf` explicitly. One card per currency: the buckets total, the accounts total, each account with its balance and date or a "No balance" label with an icon, and the difference, always signed, with a label ("Accounts hold more", "Accounts hold less", or "Settled" in the success colour with a check icon). Notes: `balance_missing` as a warning naming the account when there is one ("Spare has no balance recorded on or before <date>. Record its balance, or archive it if it is closed.") and counting them when there are several (full sentences, names never joined into a sentence; the accounts are marked in the list), with *Record balances* carrying the day; `no_accounts` as info ("There is no account in <currency> to compare with."); `mixedDates` as info ("The balances are from different days."). One caption at the top: investment buckets are not included.
  - *Hidden row (the developer's decision):* a `no_accounts` row whose buckets side is zero is not shown (an empty `Unallocated` cannot be archived, so it would stay forever; there is nothing to compare). A `no_accounts` row with money stays. When every row is hidden, the page shows its empty state. Recorded in DESIGN 8.
  - *Resolve with an adjustment:* goes to `entries/new?kind=adjust&reconcile=<asOf>&currency=<code>`. The form reads `GetReconciliation(asOf)` again and takes the proposal from the Api, never from the address, so a stale link never prefills an old amount; when the row has no proposal any more (settled, or a reason now set) the form says so and links back. Amount, direction and date (`asOf`) are fixed: shown, not editable (another amount would not settle the difference; the ordinary form is for anything else). The bucket is editable among the savings buckets of that currency and its `Unallocated` (investment buckets do not count, other currencies would be wrong); `Unallocated` preselected when proposed, otherwise none and the hint "Choose a bucket that holds at least <amount>". The note is prefilled "Reconciliation on <date>", editable and required. No check of funds before sending (the server checks invariant 1 on every day from `asOf` on; the form knows at most today): `bucket.insufficient_funds` is shown in the summary as today. After a write: back to `/reconcile?asOf=<same day>` with a snackbar.
  - *Journal (the developer's decision, extends DESIGN 8):* a `BalanceObserved` row reads "<account>: balance <amount>" with the "No money moved" label; the Amount column stays empty; a reversed one has its line struck through. Accounts are loaded with archived ones to name them ("Unknown account" otherwise). *Reverse* is offered only while the account is active (mirrors `account.archived`; the server still checks); its dialog says that no money moves, without the past-month sentence of definitions. The switch hides balances with the definitions and reads "Show entries that move no money". The bucket filter needs nothing (the server leaves these rows out).
  - *Overview:* a *Reconcile* button next to *Allocate a payment*.
- **Result:**
  - **Built** as decided above, Web only (no back-end change). New areas `Accounts` (`AccountsClient`, `AccountRow`, `AccountFormModel`, `RecordBalancesForm`, `AccountDialog`, `ArchiveAccountDialog`, `AccountsTab`) and `Reconcile` (`ReconciliationClient`, `ReconciliationView` with `ReconciliationRow`, `ReconcileLinks`); `Entries/ReconcileAdjustment.cs` (the request read from the address, the proposal read from the Api); pages `/accounts/balances` and `/reconcile`; `BucketsPage` with the tabs; `AddEntryPage` in reconcile mode (`EntryFormModel.ApplyReconciliation`: kind, amount, direction and date read from the proposal whatever is assigned, targets limited to the currency's savings buckets and its `Unallocated`); `JournalRow` takes the accounts (a required fourth parameter), with `IsBalance` and `MovesNoMoney` (`CancelsLoadedDefinition` renamed `CancelsLoadedNoMoneyEntry`; `IsDefinition` keeps its meaning) and `Journal.ReverseBalanceText` / `Journal.ReverseBalanceTitle`; the Overview's *Reconcile*; resource texts. CLAUDE.md lists the two new area folders.
  - **Settled during the step** (raised by the implementer, accepted in review): a negative balance typed in the form is the Web code `input.balance_negative` (the server answers only `validation.failed`, rule `NotNegative`); the `groupId` is sent also with one line (the server takes it); after saving, the record page stays with a new form (new IDs, same day) and the snackbar offers *Reconcile*; the record form has no tags field; the reconcile mode's page title and heading are "Resolve with an adjustment", also in the "Nothing to settle" state; no navigation change (step 9).
  - **Found in review** (CHANGES REQUIRED, then approved with nits; all fixed here except the last two): the accounts' total was shown when the Api gives no difference (a partial total with `balance_missing`, 0,00 with `no_accounts`; C4 is all or nothing): now "Not available", pinned by a theory; the adjustment form rendered its ordinary editable state while the proposal loaded (a quick owner could review a typed amount): the form now appears only after the Api answers; a bare `/reconcile` did not put the day in the address: it is replaced with `?asOf=`; the *Resolve* button's accessible name did not start with its visible label (WCAG 2.5.3); addresses built in one place (`ReconcileLinks`); the Accounts description's layout; a balance's reversal title with two colons; a test name. Found in the screenshots and fixed: "Last recorded: No balance yet" (now "No balance recorded yet"), the archive and unarchive texts for an account without a balance, and the "Nothing to settle" heading; the archive text's grammar. Left as they are: while the proposal loads, the page title and heading still read "Add entry" (the figures never come from the address); `AccountRow.HasBalance` checks the balance only, while the contract sets the balance and its date together.
  - **Verified:** tests first in `FinTrack.Web.Tests` (clients, `AccountRow`, `AccountFormModel`, `RecordBalancesForm`, `ReconciliationView` with the hide rule both ways, `ReconcileAdjustment`, the Journal's balance rows): 189 new tests. Hand mutations, each compiling and caught by the Web tests: the hide rule without the buckets side (2 failures), archive blocked only above 100 (2), a blank line counted as recorded (1), the direction not fixed by the proposal (2), a balance reversible with an archived account (1); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. End to end with `run-local.ps1` against `fintrack_e2e_2_step05`, offline rates: rows 1 to 3 and 5 to 7 seeded through the Api (Cushion 10 800,00, Car 2 800,00 PLN, Holiday 500,00 EUR), then rows 8 to 10 through the UI with the screenshot helper's clicks and typing, checked through the Api after each step (62 checks, all passing): the record form's summary writes nothing; three balances recorded in one group, Spare left blank; PLN "Spare has no balance", EUR +5,00 with an increase of `Unallocated (EUR)`; Spare archived from the Accounts tab after its confirmation; PLN 13 600,00 against 13 580,00, -20,00, a decrease with no bucket preselected; resolved with a decrease of Cushion 20,00 (note "Reconciliation on 07.12.2026", dated `asOf`) and the proposed increase of `Unallocated (EUR)` 5,00; both differences 0,00 and "Settled"; the resolve link opened again shows "Nothing to settle"; the Overview shows Cushion 10 780,00 and `Unallocated (EUR)` 5,00; a wrong Cash balance of 999,00 (recorded through the Api) reversed from the Journal (struck line, "Reversed"), PLN settled again; yesterday's reconciliation reports the missing balances. The first two UI runs failed on faults of the test script (a list unrolled by PowerShell, then the pl-PL date written `7.12.2026` while the app writes `07.12.2026`); each failure was read, the script fixed, and the last run made on a dropped database. Screenshots at 360 and 1280 px, light and dark, of the Accounts tab, the record form and its summary, `/reconcile` with a reason, with a difference, settled and on a past day, the prefilled adjustment form and its summary, and the Journal; the archive and reversal dialogs, "Nothing to settle" and the Overview at 1280 light; each looked at. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3508, 3505 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); creating, renaming and unarchiving an account and the "Show archived" switches through the UI (accounts were created through the Api; the dialogs' logic is covered by the Web tests); the date pickers by clicking (the past day was opened through the address); the archive dialog's corrected grammar in a screenshot (fixed after the last run); keyboard-only use and a screen reader; Stryker (step 24). *Merged as PR #69 (`7250f2f`); CI green on the pull request and on `main` (3508 tests, 3 explicit skipped).*

### [x] Step 6. Month-end history in the state builder (M)
- **Goal:** one replay gives every month end (C6).
- **What we do (tests first):**
  - `BudgetState.ReplayMonthEnds`.
  - `PlanSchedule.StandingAt(plan, month)`: accrued, contributed in the month, waived in the month, shortfall carried out.
  - Property tests: a checkpoint equals `Replay` of the entries dated through that month end; the sum of each month's contributions per plan equals the plan's contributions; `StandingAt` of the current month agrees with `Standing`.
- **Done when:** properties green with `CsCheck_Time=20`; replay of the realistic generated journal still near 1.5 ms (one explicit run of `ReplaySpeedTests`).
- **Depends on:** 1. **Agent:** `budget-ledger`.
- **Decided with the developer before the step (7 Dec 2026).** Domain only; no new entry type, command, stored shape, contract or function. Recommended and taken:
  - *Checkpoints:* `BudgetState.ReplayMonthEnds(buckets, journal, today, from, to)` returns one `MonthEnd(Month, Day, State)` per month from `from` through `to`, oldest first, each holding a whole `BudgetState` (step 15 needs buckets, loans and plans per month). States are immutable and share their lists, so a checkpoint is a reference to a state the replay builds anyway; only the months in range are kept, and the replay stops after the end of `to`. `Apply` and `Replay` are unchanged.
  - *As known today (C6, step 4):* reversals are resolved over the whole journal first, exactly as in `Replay`, so a checkpoint is the state after the entries dated through its `Day` plus every reversal whatever its date: `BudgetSnapshot.StateOn(Day)`. A past month's `Day` (its state's `Today`) is its last day; the current month's is today ("the current month's point is today's").
  - *Edges:* every month in range has a point; a month without entries repeats the previous state with its own `Day`; a month before the first entry has the empty state (every bucket at zero). `from` after `to`, or `to` after the month of `today`, is a bug (`ArgumentOutOfRangeException`); callers refuse a future month first (step 8's `report.month_in_future`). Nothing is clamped.
  - *`PlanSchedule.StandingAt(plan, month)`* from today's plan (today's definitions, C6): `Accrued` = `Accrual(plan, month)` (pauses and the limit cap stay in that one place); `Contributed` = the effective deposits and transfers linked to the plan dated in the month (reversed ones are already left out by the replay); `Waived` = the effective part (`EffectiveWaivers`' rule, per waiver) of the waivers dated in the month; `ShortfallCarriedOut` = max(0, accrued through the month - contributions dated through it - effective waivers dated through it). For the current month `ShortfallCarriedOut` equals `Standing.DueNow`; summed over the months, `Contributed` and `Waived` equal the plan's `Contributed` and `Standing.Waived`. A month before the plan's start or after its end accrues nothing and carries its shortfall on.
  - *Dated contributions:* `Plan` gains `Contributions` (date and amount, in replay order), filled in `BuildPlans` next to `Contributed`; `Plan` is a Domain record, never stored. `StandingAt` throws when they do not add up to `Contributed` (a bug).
  - *Independent models:* accruals against the Domain tests' month walk, contributions and waivers against sums filtered from the generated journal; checkpoints against one `Replay` per month end of the entries dated through it plus every reversal (compared by balances, loans with their repayment plans, plans with their definitions, contributions and standing, limit and `NetContributed` histories, limit breaches, first overdraft and over-repayment, account balances). `BudgetModelTests.CheckInvariants` checks the same on every random history, so every entry type joins.
  - *Speed:* `ReplaySpeedTests` gains a timed `ReplayMonthEnds` over the whole realistic and large journals.
  - *End to end:* none; no function calls the new code, and `BuildPlans`' extra field is covered by the Api integration tests against MongoDB.
- **Result:**
  - **Built** as decided above, Domain only. `BudgetState.ReplayMonthEnds` and `MonthEnd(Month, Day, State)` (`Replay` shares its resolving of reversals and its empty state through two private helpers, unchanged in behaviour; a private `OnDay` copy changes only `Today`); `Plan.Contributions` with `PlanContribution(OccurredOn, Amount)`, filled in `BuildPlans`; `PlanSchedule.StandingAt` and `PlanMonth(Month, Accrued, Contributed, Waived, ShortfallCarriedOut)`; the waiver rule moved into one per-waiver place (`EffectiveWaiverAmounts`), which `EffectiveWaivers` sums, so `Standing`, `Periods` and `ShortfallAt` are unchanged. `ReplaySpeedTests` times `ReplayMonthEnds`.
  - **Settled during the step:** C6's claim that invariant 6 keeps past accruals as they were is not exact: a plan created with a past start adds catch-up months, and in a bucket with a limit a money entry dated in the past, or the reversal of one, changes `NetContributed` and so the cap of later months (invariant 6 is checked only for definition entries). Today's definitions stay the rule ("as known today"); the developer approved rewording C6 here, its decision-log row, ARCHITECTURE 13 and `StandingAt`'s documentation (the reviewer widened the cap case from "into a bucket" to any money entry or reversal). Raised by the implementer and accepted in review: the property tests use their own history generator with IDs from the generator, since `PlanJournal` and `LimitJournal` use `Guid.CreateVersion7()` and a failing seed would not replay; generated pauses sit in non-overlapping slots, because `EffectiveEnd` assumes pauses never overlap (B10, enforced by the handlers), and no Domain guard is added; a waiver's effective part uses the plan's total contributions, as `Standing` does, so a waiver later voided by a contribution shows nothing in its month and that month carries the shortfall the later contribution paid (step 8's "as known today" caption covers it).
  - **Found in review** (approved with nits, then approved): for plans in a bucket with a limit, the accrual walk fell back to `PlanSchedule.Accrual` and checked only an upper bound; the walk now models the room itself from the journal's money entries (as `LimitPropertyTests`) and checks every plan by equality; the range's two bounds came from one generated number (now two); a missing space. Left as they are: `StateView` exists twice (Domain and Application tests, which do not reference each other); `StandingAt` walks from the plan's start each call, so a table of N months costs O(N^2), and each checkpoint builds its own `Plans` on first read (step 15 times what it reads and adds a one-pass walk if needed).
  - **Verified:** tests first: 35 new Domain tests (14 checkpoint examples, 14 `StandingAt` examples, 7 CsCheck properties: each checkpoint equals `Replay` of the entries dated through its day plus every reversal, in a full and a narrower range; per plan the months' contributions and waivers add up to the totals and the contributions equal sums filtered from the journal; each month's accrual equals an independent month walk with pauses and the limit cap; the current month's carried shortfall equals `Standing.DueNow`; the carried shortfall equals the independent running sum; a coverage property requiring every entry type, capped plans, effective waivers, both pause modes, a carried shortfall, a reversal after its entry, repayment plans and limit breaches). `BudgetModelTests.CheckInvariants` checks the checkpoints and monthly contributions on every random history of the real handlers. The new properties and the model test each run once with `CsCheck_Time=20`, green. Hand mutations, each compiling and caught by the Domain tests: entries of a month's last day left out (3 failures), the current month ending on its last day instead of today (5), a checkpoint keeping the replay's today (3), the carried shortfall ignoring the month's own contributions (4), the month's waivers counted cumulatively (3); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. `ReplaySpeedTests` twice, explicit, Release: realistic `Replay` 1.5 and 2.1 ms median, `ReplayMonthEnds` over every month end 1.5 and 2.2 ms (figures in `test-audit.md`, "Replay speed"). Debug and Release 0 warnings; `dotnet test` (Release) 3543, 3540 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); no end-to-end run (as decided: nothing in the app calls the new code); the large size's overview median varied between the two timing runs (104.0 and 76.3 ms, against 69.9 recorded in 1b) while its loader and replay did not, read as machine noise; reading `Plans` on every checkpoint is not timed; Stryker (step 24). *Merged as PR #71 (`5e7d36f`); CI green on the pull request and on `main` (3543 tests, 3 explicit skipped).*

### [x] Step 7. Historical FX rates (M)
- **Goal:** rates for any past date, without inventing one (C5).
- **What we do (tests first):**
  - Kernel `IFxRateProvider.GetRatesOnAsync`.
  - Frankfurter: the time-series request, its strict answer reader (a recorded answer as a fixture), stored sets per day, a set never re-fetched.
  - Coverage (C5): settle the exact rule with the developer first (a set from a current-rate fetch never stands in for later published days; at most 7 days without publication); a gap with `fx.rate_unavailable` on failure; logs name the failure kind and dates, never a rate.
  - Integration tests against MongoDB with a fake HTTP handler: weekend month end, Easter, offline with and without stored sets, one request per call however many dates.
  - ARCHITECTURE 3 wording checked against the code.
- **Done when:** the current-rate behaviour is unchanged (existing tests); the live test (`AgainstTheRealService`, explicit) gains a time-series case and passes once by hand.
- **Depends on:** 1. **Risks:** the endpoint's exact shape; an empty range answer. **Agent:** `senior-implementer`.
- **Decided with the developer before the step (7 Dec 2026):** the fetched ranges are recorded (new reference collection `ref_fx_rate_ranges`); "fetched today" of the current rule reads the set with the newest rate date; the recorded fixture is a real Frankfurter answer (public central-bank rates are reference data, not owner data: rule 14 says so now). Recommended and taken:
  - *The endpoint (four requests by hand, 7 Dec 2026):* `/v1/{start}..{end}?base=EUR&symbols=...` answers `{ amount, base, start_date, end_date, rates: { "yyyy-MM-dd": { PLN, USD } } }` with published days only. `start_date` moves back to the last published day on or before the requested start (`2024-03-24..` starts on Fri 22 Mar; `2024-03-30..2024-03-31`, without a published day, answers Thu 28 Mar), so the answer always holds the rate in force on the start; an end after the last publication stops at it; before the first data the start moves forward (`1998-12-20..` starts on 1999-01-04). An empty answer was not seen.
  - *Coverage:* a set is stored per published day as now. `ref_fx_rate_ranges` holds `{ _id, schemaVersion: 1, base: "EUR", from, to, recordedAt }` (dates `yyyy-MM-dd`): every rate published from `from` through `to` is stored. A fetch records `from` = the answer's first day and `to` = the requested end, at most the day before the fetch's UTC day (today's rate may not be published yet) and past the answer's last day only over the Saturdays and Sundays right after it (refined in review, see the Result), written only after its sets and not again when the recorded ranges already contain it. A date D before today (UTC) is covered when a set dated D is stored (final, whoever stored it: it is D's own rate), or when the newest stored set S before D is at most 7 days before D and the recorded ranges together contain every day from S's date through D; the answer is then S with its rate date. A date on or after today (UTC) is never covered by a range: it is answered as the current rule does (the set with the newest rate date when it was fetched today and at most 7 days before the date, otherwise from the fetch), but never by the newest-stored fallback; a date more than 7 days after today is a gap without a request (added in review).
  - *Signature:* `GetRatesOnAsync(dates, currencies, cancellationToken)` answers per distinct date a `Result<FxRatesOn>`: `FxRatesOn` (kernel) holds the asked `Date` and the `RateDate`, and `Rate(from, to)` gives an `FxRate` dated `RateDate`, crossed through EUR as the unrounded quotient (a currency not asked is a bug). A gap is `Unavailable` `fx.rate_unavailable`, also when an asked currency is missing from the set (all or nothing per date). Fewer than two distinct currencies: identity without a lookup, `RateDate` the asked date. No dates: an empty answer without a request.
  - *Fetch:* the dates not covered in one request from the earliest of them to today (UTC), every registered currency against EUR, the existing time-out. Ending at today keeps the current rule exact (the newest set by rate date is the latest the source had) and covers every recent day at once. The strict reader refuses (as a failed request: logged, nothing stored) a `base` other than EUR, `rates` missing, not an object or empty, a key that is not `yyyy-MM-dd` or after the requested end, a day without a quoted currency or with a rate that is not a number above zero, two returned days more than 6 days apart (added in review); `amount`, `start_date`, `end_date` and other currencies are ignored. A first day after the requested start is accepted; dates before it stay gaps. After a fetch each date is answered from the stored and returned sets by the same rule; a failure (offline, time-out, an error status, a bad answer) leaves every date not covered as a gap and still answers the covered ones. The caller's cancellation is passed on, never a gap.
  - *A past set is final:* the time-series path only inserts (one unordered bulk write; a duplicate key from a concurrent writer is retried once and then matches), so a stored set is never changed by it, except that the newest returned day's `fetchedAt` is set to the fetch time (its rates untouched; decided during the step, see the Result). The current path keeps its upsert, which only touches the latest rate date.
  - *The current rule:* "fetched today" is the set with the newest rate date, fetched today (it was the most recently fetched set; series sets all carry their fetch time). Without a time-series fetch the behaviour is unchanged (existing tests); after one, current totals can use today's set earlier the same day, never an older one.
  - *Logs:* a failed fetch logs the failure kind, the HTTP status, the requested range and the number of dates left as gaps; never a rate.
  - *Tests:* the coverage rule as a pure function with the cases above and a CsCheck property against its own model (a random publication calendar with weekends, holidays, an Easter run and stale runs, and random fetch histories): every answer that succeeds has exactly the true rate date in force. Integration against MongoDB with a fake handler that counts requests and records their addresses; raw-BSON tests of the range document and of series sets. The live test gains a time-series case (Easter 2024).
  - *End to end:* none; nothing in the app calls the new lookup before step 8.
- **Result:**
  - **Built** as decided above, Shared only (no Budget change besides the two test fakes, which throw `NotSupportedException` for the new method). Kernel: `IFxRateProvider.GetRatesOnAsync` and `FxRatesOn` (units per one common reference currency, so the kernel never names EUR; it refuses a rate date after the date, a rate of zero or below, and a currency not asked). Infrastructure: `FxRateCoverage` (the rule as a pure function: `RateDateFor`, `RangeOf`, `CanBeCovered`, `Contains`), `FxRateRange` in `ref_fx_rate_ranges` (hand mapping, every element required, refuses `to` before `from`; index `base_from`, not unique), `FrankfurterFxRateProvider.GetRatesOnAsync` (ranges read, then sets, then at most one series request, read by a strict reader; sets inserted, the newest returned day's `fetchedAt` set, then the range recorded), `GetRateAsync` reading the newest rate date; `ReferenceCollection` gains `FindManyAsync`, `InsertAsync`, `InsertMissingAsync` (an unordered bulk of `$setOnInsert` upserts, retried once on a duplicate key) and `SetAsync` (`$set` of named fields, never an insert, never `_id`). `AddFxRates` registers the new collection and its index. Rule 14 (CLAUDE.md), CONVENTIONS and the reviewer's checklist allow public reference data as published; the fixture is a real Frankfurter answer (Easter 2024), byte for byte.
  - **Settled during the step** (raised by the implementer or the review, recommended and taken; each checked in review): after a successful series fetch the newest returned day's `fetchedAt` is set to the fetch time (rates untouched), otherwise every lookup of a weekend day fetched again and was a gap offline while current totals answered; a date after today is asked from today; a date more than 7 days after today can never be covered and is a gap without a request; a returned day already stored is answered with the stored values; "empty answer" is the failure kind of an empty `rates` object, "sparse answer" of two returned days more than 6 days apart (the whole history 1999-01-04 to 2026-12-07, fetched once by hand: 7152 daily sets, at most 5 days between publications; 2020 to 2024 alone: 1284 sets, so long ranges are not thinned); the read window is the earliest asked date minus 7 days to the latest, plus the newest set for today or later. A range is not recorded again when the recorded ranges already contain it.
  - **Found in review** (CHANGES REQUIRED, then approved with nits, then approved; all fixed here): the sets were read before the ranges, so a concurrent fetch could show its range without its sets and answer a past date with an older set: ranges are read first now, pinned by a test that records the driver's `find` commands (`TheRanges_AreReadBeforeTheSets`); the 7-day bound for today and later was in the code but not in the docs (documented), and a far-future date fetched and recorded a range on every call (now a gap without a request, ranges not repeated); a range ended at yesterday even when the source was late with a weekday, which would have made that day count as unpublished for good: a range now reaches past the answer's last day only over the Saturdays and Sundays right after it (the only calendar knowledge used, and only toward a gap); the sparse-answer guard; the property model now models the `fetchedAt` refresh, a late source and its own range rule; the decision-log rows, two doc comments, and the missing-element tests pinned per element (a missing `to` fails with "No matching creator", since `To` is validated). Left as it is: a parse failure logs HTTP status 0, as the current path does. For later: past sets are final and the reader requires every registered currency, so a currency registered later is a gap on dates whose set was stored before it (the step that registers one decides about a backfill).
  - **Verified:** tests first: 125 new tests (unit: `FxRatesOn`, the coverage rule with the cases of the table above and the edges of the 7 days, today and yesterday, the weekend run and `CanBeCovered`, and a CsCheck property over its own model of a publication calendar with weekends, holidays, an Easter run, stale runs, current fetches, series fetches and a late source: every answer has exactly the true rate date in force; integration against MongoDB with a fake handler that counts and records requests: a Sunday month end, Easter 2024 from the recorded answer, offline with and without stored sets, 60 month ends in one request and none on a second call, stored sets never changed, a concurrent writer, 25 bad answers that store nothing and log the failure kind without a rate, the caller's cancellation against a time-out, the Saturday refresh, the current rule after a series fetch, identity and empty calls, raw-BSON shapes of a range and of a series set; the Api composition test checks both collections and indexes). Every existing current-rate test passes with its assertions unchanged. The live test `AgainstTheRealService` (explicit) gained a time-series case (29 and 31 Mar 2024 answered with rate date 28 Mar 2024, and a full week of June 2025 stored after a series to today); run by hand twice, on 7 Dec 2026 at 21:52 and on 8 Dec 2026 at 02:59 after the review fixes, both passing. Hand mutations, each compiling and caught: a set exactly 7 days back not bridging (1 failure), the range union accepting a one-day hole (3), today answered by a set fetched yesterday (2), the oldest returned day refreshed instead of the newest (1), a currency missing from a set answered as rate 1 (1); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental` (Debug, 0 warnings; the machine went to standby during that build, so its 4.5 h are sleep, not build time). Release 0 warnings; `dotnet test` (Release) 3668, 3665 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F; no test database left.
  - **Not verified:** CI (runs on the pull request); no end-to-end run (as decided: nothing in the app calls the new lookup; the current rule's query change is covered by the existing integration tests); the model test with `CsCheck_Time=20` (not needed: the Budget state builder is unchanged); the duplicate-key retry of `InsertMissingAsync` is not exercised deterministically (MongoDB retries such upserts itself; a test with 8 concurrent writers passes either way); Stryker (step 24). *Merged as PR #85 (`ffdd95e`); CI green on the pull request and on `main` (3668 tests, 3 explicit skipped).*

### [x] Step 8. Monthly report, back end (M)
- **Goal:** the month in figures (C7).
- **What we do (tests first):**
  - `GetMonthlyReport(month)` in `Contracts/V1/Reports`, every field documented, from steps 6 and 7. Income is deposits only; opening balances, adjustments and transfers are their own lines; loans opened and repaid; plans; net worth at start, end and change, per currency and converted with rate dates.
  - `report.month_in_future`; function `GET /v1/reports/monthly`; pinned JSON test.
- **Done when:** scenario rows 4, 5 and 11 hold in a handler test built from the same entries; a plan-linked transfer is never income.
- **Depends on:** 6, 7. **Agent:** `implementer`.
- **Decided with the developer before the step (8 Dec 2026).** No stored shape, entry type or command changes; the state builder is unchanged. Recommended and taken:
  - *Net worth* of a currency at a point: the sum of `Available` over every bucket of that currency in the checkpoint's state (savings, `Unallocated`, investment buckets at net invested, archived buckets). The same figure as the overview's per-currency total (archived buckets hold zero today), so the current month's end equals it. Loans to the outside are not counted (`Available` leaves out outstanding principal). Reconciliation leaves investment buckets out because accounts hold market value; that reason does not apply here, and the DTO says so.
  - *Month:* `?month=yyyy-MM`, optional, default the current month in the owner's time zone (`RequestValues.QueryMonth`; unreadable: `validation.failed`, rule `QueryFormat`, at `month`). Then `settings.not_found`, then `report.month_in_future` (422, no parameters). A month before the first entry is an ordinary answer without sections. `0001-01` has no previous month end: `validation.failed`, rule `MonthRange`.
  - *Lines:* from the effective entries (reversed entries and reversals left out over the whole journal, as the checkpoints do) dated from the month's first day through its end day (the last day, or today for the current month), so a reversal dated later removes its entry from this month (as known today) and a reversal is never a line. Each amount in its own currency's section: `income` = `Deposit` only (plan-linked or not); `openingBalances` = `OpeningBalance`; `spends` = `Spend`; `transfersIn` = `Transfer.ToAmount` in the destination's currency, `transfersOut` = `FromAmount` (fee included) in the source's, so a same-currency transfer gives both and a plan-linked transfer is never income; `adjustmentsUp` and `adjustmentsDown` by direction; `loansOpened` = every `Borrow` principal, `loansOpenedToOutside` those without a destination; `loansRepaid` = every `Repayment`, `loansRepaidFromOutside` those without a source; `waived` = the sum of the plan rows' effective waivers. Definitions and `BalanceObserved` move no money and give no line.
  - *Identity* (a property test): per currency, end - start = income + openingBalances + transfersIn - transfersOut - spends + adjustmentsUp - adjustmentsDown - loansOpenedToOutside + loansRepaidFromOutside. It is exact because net worth sums `Available` over every bucket and the two checkpoints differ by exactly the month's effective entries (4.3: a borrow or repayment between buckets nets to zero).
  - *Plans:* a row for each plan whose months cover the month (from `ValidFrom` through `EffectiveEnd`, or open), paused and skipped months included, or with any non-zero figure in it (an ended plan carrying a shortfall, a contribution before the start); archived buckets' plans by the same rule; in creation order. Figures from `PlanSchedule.StandingAt` (today's definitions, C6); `paused` = the pause mode covering the month, or null.
  - *Contract* (`Contracts/V1/Reports`, every field documented): `GetMonthlyReport(YearMonth? Month)` returns `MonthlyReportDto(month, startDay, endDay, knownOn, reportingCurrency, currencies, reporting)`; `MonthlyCurrencySectionDto(currency, netWorthStart, netWorthEnd, netWorthChange, income, openingBalances, spends, transfersIn, transfersOut, adjustmentsUp, adjustmentsDown, loansOpened, loansOpenedToOutside, loansRepaid, loansRepaidFromOutside, waived, startConversion?, endConversion?, plans)` with `V1.Overview.ConversionDto` reused; `MonthlyPlanDto(planId, bucketId, bucketName, accrued, contributed, waived, shortfallCarried, paused?)`; `MonthlyReportingSummaryDto(start, end, change?)` with a new `ConvertedTotalDto(amount?, rateDate?, unavailableReason?)` (step 15 reuses it per point). A section for each currency with a non-zero net worth at either point, line or plan figure; the reporting currency first, then by code. The "as known today" caption text is the Web's (step 9); the DTO gives `knownOn`.
  - *FX:* one `GetRatesOnAsync` call for the start day and the end day (today for the current month, never `GetRateAsync`, so offline today is a gap here while the overview uses its fallback), for the reporting currency and the sections' currencies; no call when every section is in the reporting currency or there is none. Each currency converted once (banker's rounding) and summed. **All or nothing per point** (refines C7's "the converted summary is left out"): start and end each have their amount with the rate date or the reason; `change` only when both have one (it includes the rate's movement). Nothing to convert: the reporting currency's own figure with `rateDate` null.
  - *Tests:* the handler test from scenario rows 1 to 11 through the real handlers (row 6 by `PausePlan` per plan, row 7 by `AllocatePayment` with two repayment lines, since steps 10 and 12 come later), expected figures of rows 4, 5 and 11 written by hand; a plan-linked transfer never income; FX cases with the fake (one call with its dates and currencies; today for the current month; an end-only gap; no call without a foreign section); CsCheck properties: income equals an independent sum of effective deposits, and the identity with start and end from `BudgetSnapshot.StateOn`; the pinned JSON; function tests; owner isolation through the Api; both fakes' `GetRatesOnAsync`.
  - *End to end:* `run-local.ps1` against `fintrack_e2e_2_step08`, rows 1 to 7 and 10 seeded through the Api, the reports of M-2, M-1 and M checked against rows 4, 5 and 11, online (real Frankfurter) and offline (M-1's end sets deleted).
- **Result:**
  - **Built** as decided above. Contracts V1 `Reports`: `GetMonthlyReport`, `MonthlyReportDto`, `MonthlyCurrencySectionDto`, `MonthlyPlanDto`, `MonthlyReportingSummaryDto`, `ConvertedTotalDto` (every field documented; `ConversionDto` and `PauseMode` reused). Application: `GetMonthlyReportHandler` (one `ReplayMonthEnds` for the previous month's end and the month's end, the lines from the effective entries dated in the month, plan rows from `PlanSchedule.StandingAt`, at most one `GetRatesOnAsync` call) and `GetMonthlyReportValidator` (`MonthRange`), registered in `AddBudget`. Domain: `report.month_in_future`. Api: `RequestValues.QueryMonth` and `GetMonthlyReportFunction` (`GET /v1/reports/monthly?month=`). Web: only the error text. Test fakes: `FakeFxRateProvider.GetRatesOnAsync` (per-date sets or gaps, every call recorded, identity calls included) and `FixedFxRates.GetRatesOnAsync` (EUR and PLN on every date, rate date the date).
  - **Settled during the step** (raised by the implementer or the review, recommended and taken; each checked in review): plan rows are read from today's state, not from the month end's: a plan created today with a past start is not in a past month's checkpoint, and C6 reads past months with today's definitions (row 4 depends on it); a currency gets no section for a covering plan with no figures alone; `startDay` is the previous month's last day (the day of `netWorthStart` and of the start's rate); a currency whose net worth is zero at a point needs no rate there, and only the days that need one are asked (found in review: the month a first foreign bucket opens would otherwise lose an exact start total to a gap; ARCHITECTURE 13 and its decision-log row say so).
  - **Found in review** (approved with nits, then approved with nits; fixed here): the zero-worth rate above; `FixedFxRates`' call log was unread and racy on a shared instance (removed, with its own tests); the pinned JSON had no conversion or gap (a hand-built report now pins both, with a skipped plan); contract wording (the rate date of a point's single set, plan rows in the replay order of their creation). Left as they are: the Api tests read the UTC date apart from the server's clock (the existing pattern, a run across midnight UTC could fail); the one call asks every needed currency on both days, so a currency registered after a stored set could make a point a gap although it is zero there (with step 7's note on a currency registered later).
  - **Verified:** tests first: 52 new tests. Handler tests from scenario rows 1 to 11 through the real handlers (row 6 by `PausePlan` per plan, row 7 by `AllocatePayment` with two repayment lines), rows 4, 5 and 11 with every line written by hand; a plan-linked transfer counted as contributed and a transfer, never income; reversals dated in a later month; an archived bucket that held money then; an investment bucket; the FX calls (one call, its days and currencies, today for the current month, no call without a foreign figure, gaps per point, rounding once per currency); `settings.not_found`, `report.month_in_future`, `MonthRange`. CsCheck properties over random two-currency histories through the real handlers: income equals the effective deposits dated in the month summed from the journal; end - start equals the lines per currency, with start and end from `BudgetSnapshot.StateOn`. Function tests, owner isolation through the Api, the pinned JSON. Hand mutations, each compiling and caught by the Reports tests: a transfer in counted as income (5 failures), every borrow counted as to the outside (2), a reversal dated later ignored (4), plans read from a past month's end (4), the change set when only one point converts (2); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. End to end with `run-local.ps1` against `fintrack_e2e_2_step08`: rows 1 to 7 and 10 seeded through the Api, then the reports of M-2, M-1 and M against rows 4, 5 and 11, `report.month_in_future`, an unreadable month and the default month; online (74 checks): one time-series request stored 28 sets and one range, the Saturday month end 31 Oct answered with the rate of 30 Oct, M-2's start of zero without a rate; offline after deleting the sets of 23 to 30 Nov (52 checks): M-1's end and M's start gaps with `fx.rate_unavailable` and the sections unchanged, M-1's start still converted, today answered by the set fetched today. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3720, 3717 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F in code.
  - **Not verified:** CI (runs on the pull request); the model test with `CsCheck_Time=20` (not run: the state builder and the write path are unchanged); the live Frankfurter test (the provider is unchanged; the online end-to-end run used the real service); the Web page and CSV (step 9); Stryker (step 24). *Merged as PR #86 (`6257b1f`); CI green on the pull request and on `main` (3720 tests, 3 explicit skipped).*

### [x] Step 9. Web: Reports page, monthly report, CSV, navigation (C)
- **Goal:** read and export the month (C7, C10, C18).
- **What we do:**
  - Navigation: drawer gains Reports; bottom bar of five with More (sheet: Buckets, Loans, Settings).
  - `/reports` with the monthly report as the first tab: month picker, currency sections, converted summary with rate dates or the reason, the "as known today" caption, *Export CSV*.
  - `CsvWriter` (plain class, tests for separators, quoting, BOM, `pl-PL` and `en-US`).
- **Done when:** report screens at both widths and themes; the CSV opens as columns in a spreadsheet in `pl-PL`; every existing page still reachable on phones.
- **Depends on:** 8. **Agent:** `frontend-implementer`.
- **Decided with the developer before the step (8 Dec 2026).** Web only; no Budget change, no new package. Recommended and taken:
  - *Navigation (C10):* the drawer lists Overview, Buckets, Plans, Loans, Reports (icon `Assessment`), Journal, Settings. On phones the bottom bar has five items of equal width (72 px at 360): Overview, Plans, Journal, Reports, More (icon `MoreHoriz`). More opens a sheet (a temporary `MudDrawer` anchored at the bottom) listing Buckets, Loans and Settings; it closes on a tap outside, Escape, choosing an item or tapping More again; More carries `aria-expanded` and `aria-controls`. More, and its item in the sheet, are highlighted exactly when the drawer would highlight Buckets, Loans or Settings (`/settings/status` included); pages that highlight nothing today (`/reconcile`, `/accounts/balances`, `/allocate`, `entries/new`) still highlight nothing. `NavigationItems` gives each item its placement (bar or More) and an `IsActive(path)`, tested; a guard test reads every page's route by reflection and requires each to be a bar item, a More item, or listed with the page that links to it.
  - *Page:* `/reports?month=yyyy-MM`; the month is always written to the address (replaced, as `/reconcile` does with `asOf`); `tab=` only for later tabs (step 16), as `?tab=accounts` on Buckets. `MudTabs` with one tab "Monthly report". The month picker is `MonthField` with a new `Max` (the current month), with previous and next buttons (next disabled on the current month). Default the current month; an unreadable or future month in the address becomes the current month. Loading: skeletons; error or offline: `ErrorAlert` with Retry (`report.month_in_future` only in the race around midnight). No sections: empty state "Nothing to report for <month>", action "Show <current month>" for a past month, "Add an entry" for the current one; *Export CSV* hidden there.
  - *Caption and current month:* "As known on <knownOn>: every correction made since is included, so the figures of a past month can change when an entry is dated back or reversed." For the current month the heading reads "<month> so far", the caption adds "From <first day> through today, <today>.", and the end point is labelled "Today (<day>)" instead of "End of month (<day>)".
  - *Converted summary:* a card above the sections, "Net worth in <reporting currency>", with Start, End and Change (a row on wide screens, stacked on phones). A point with an amount shows it with "Rates of <rateDate>.", or "No conversion needed." when `rateDate` is null. A gap shows "Not available" with a warning icon and "No exchange rate is known for <day>, so this total cannot be shown. The figures per currency below are complete." (another reason code: its error text). Change: signed, with "Includes the change in exchange rates."; null: "Not available. It is shown when both totals are."
  - *Currency section:* one card per currency in the DTO's order. Net worth start and end with their days, and the change signed with an arrow and the success or error colour (DESIGN 6). Every line always shown, zeros included, unsigned as the DTO gives them, in groups: Income and spending (Income (deposits), Spends); Between buckets (Transfers in, Transfers out); Loans (Loans opened, of which to the outside; Loans repaid, of which from the outside); Opening balances and adjustments (Opening balances, Adjustments up, Adjustments down). Foreign sections show "~ <amount> at the rate of <date>" under start and end from `startConversion` and `endConversion`, nothing when null. Plans: a table on wide screens (Plan, Accrued, Contributed, Waived, Carried over, Status), a card per plan on phones; a plan is named by its bucket name, linked to `/plans/{planId}`; the pause label reuses "Paused - end moves" and "Skipped - end stays"; then "Waived shortfalls in the month: <amount>". Two columns of groups on wide screens, one on phones.
  - *Texts:* full sentences with placeholders from the resource file; days in the owner's short date, months through `MonthText`. *Export CSV*'s accessible name "Export CSV for <month>" starts with its visible label.
  - *CSV (C18):* one row per figure under one header row: Month, Currency (the section), Item, Bucket, Day, Amount, Amount currency, Rate date, Note. Per section: net worth at the start (Day = `startDay`), at the end (Day = `endDay`), the change, the 12 lines, and the start and end conversions when present (amount in the reporting currency, its rate date); per plan four rows (accrued, contributed, waived, shortfall carried over) with the bucket name and the pause label in Note; then the three summary rows with an empty Currency (a gap: Amount empty, the reason in Note); last an "As known on" row with Day = `knownOn`. Amounts with an ASCII `-`, at the currency's precision, without grouping, in the owner's decimal separator; `;` between fields when that separator is `,`, otherwise `,`; dates and months ISO; CRLF; fields quoted only when they hold the separator, a quote, CR or LF, or start or end with a space; UTF-8 with a BOM. Names written as typed. File name `fintrack-monthly-<yyyy-MM>.csv`. Download through an `<a download>` whose address is a `data:text/csv;base64,...` URL built when the report loads (no script file).
  - *Tests:* `CsvWriter`, the report-to-rows mapping, the client, the view model (month from the address, previous and next, the current month's wording, the summary's states, the empty state, the pause label), navigation (placements, highlight, every route reachable on phones), resource keys.
  - *End to end:* `run-local.ps1` against `fintrack_e2e_2_step09`, rows 1 to 7 and 10 seeded through the Api; the reports of M-2, M-1, M and an empty month and the More sheet at 360 and 1280, light and dark; the CSV read from the link's address and checked (BOM, separators, row 11's figures); once offline with M-1's end a gap. Opening the file in a spreadsheet set to `pl-PL` is done by the developer during the review.
- **Result:**
  - **Built** as decided above, Web only (no Budget or Api change, no package, no script file). `Layout/NavigationItems` (named items, `All` in the drawer's order, `Bar`, `More`, a placement per item, `NavigationItem.IsActive` with the rules of .NET 10's `NavLink`, `IsMoreActive`); `MainLayout` with the bar of four, the More button (`aria-expanded`, `aria-controls`, `aria-current` when active) and the sheet (a temporary `MudDrawer` anchored at the bottom). New area `Reports`: `ReportsClient`, `ReportsLinks`, `ReportMonth` (the month from the address), `MonthlyReportView` (with `ReportPoint`, `MonthlySectionView`, `ReportLineGroup`, `MonthlyPlanRow`), `CsvWriter` and `MonthlyReportCsv`; page `/reports`; `MonthField` gains `Max`; resource texts. CONVENTIONS lists the new area folder and the rule for a new page; DESIGN 8 (the sheet) and 12 (the report page and its CSV) describe what was built.
  - **Settled during the step** (raised by the implementer, each confirmed in review): the converted text "~ <amount> at the rate of <date>" is written with the approximately-equal sign in the resource file, as the Overview does; the start label is "Start (<day>)"; "Includes the change in exchange rates." only when a rate was used at either point (otherwise the sentence would be false); a gap with another reason shows that code's error text, a missing reason counts as `fx.rate_unavailable`; `0001-01` in the address counts as unreadable (the Api refuses it, `MonthRange`); previous, next and the picker replace the address, the empty state's "Show <current month>" is an ordinary link; the plans block and its waived line appear only when the section has plans (the waived figure is the sum of its plan rows; the CSV keeps the line); an empty Status cell without a pause, a pause as an outlined chip with the plan page's icon; the section's heading is its currency code; in the CSV the lines follow the DTO's order, Day is empty for lines, changes and plan rows, conversion rows carry the section's code in Currency and the reporting currency in Amount currency (the rate itself is not written, 13.4 asks for the rate date), a gap or a missing change keeps the reporting currency in Amount currency, every record ends in CRLF, the separator follows the currency decimal separator as `MoneyFormatter` does; the empty-state text; the export as an outlined button whose address is the `data:` URL, hidden while loading, on error and when empty; the bar and the sheet as explicit lists with a test that they cover the drawer.
  - **Found in review** (approved with nits; all fixed here except the last): choosing Reports in the navigation while the current month was shown left `/reports` without its month (the address is now corrected before the "already shown" check); More had only a colour to show that it held the current page (now `aria-current`); an unused resource text; the missing-reason fallback was not tested (a view and a CSV test added). Found in the screenshots and fixed: at 360 px the next-month button wrapped onto its own line (previous, picker and next now stay on one row, the export wraps below). Left as it is: bucket names are written to the CSV as typed, so a name starting with `=` could be read as a formula by a spreadsheet (the owner's own data, as decided).
  - **Verified:** tests first in `FinTrack.Web.Tests`, 148 new (navigation: placements, order, `IsActive`, the highlight of More, every routable page reached from the phone layout by reflection over the routes; `ReportsClient` with the Api's pinned JSON; `ReportMonth`; `MonthlyReportView`; `CsvWriter` with separators, quoting, BOM, CRLF, `pl-PL` and `en-US`, negative and zero-decimal amounts; `MonthlyReportCsv` with every row, conversions, gaps and the last row). Hand mutations, each compiling and caught by the Web tests: a comma between fields in every locale (9 failures), a field with a quote left unquoted (1), the file without a BOM (2), More highlighted for any drawer item (5), a future month in the address kept (4); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. End to end with `run-local.ps1` against `fintrack_e2e_2_step09`: rows 1 to 7 and 10 seeded through the Api with step 8's script (74 checks with the seeding, then 54 report checks again, all passing online); the reports of M-2, M-1 and M through the UI, checked against rows 4, 5 and 11 (M: PLN income 0,00, adjustments down 20,00, loans opened 500,00, repaid 1 000,00, Car skipped with 200,00 carried, 13 100,00 to 13 580,00, +480,00; EUR adjustments up 5,00); a bare `/reports` corrected to the current month; `aria-current` on More on `/loans`. Then offline after deleting the sets of 23 to 30 Nov: M-1's end "Not available" with its reason and its change not available, the sections unchanged, M-1's start still converted. The CSV read from the export link's address in the browser and decoded (M and M-1): starts with EF BB BF, `;` between fields with `,` decimals in `pl-PL`, CRLF on every record (44 each), the same figures as on screen and in row 11, the gaps with an empty amount and the reason; the developer opened the file of month M in Excel set to `pl-PL` during the review: it opens as columns. Screenshots at 360 and 1280 px, light and dark, of M-2, M-1, M (two currencies, the current month's wording), an empty month, the More sheet at 360, and M-1 offline with the gap (taken after the month bar's fix, at both widths and themes); each looked at. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3868, 3865 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F except the deliberate ones in the resource file.
  - **Not verified:** CI (runs on the pull request); the `en-US` file only in the tests (the end-to-end owner is `pl-PL`); the More sheet's closing by Escape, by a tap outside and by More again, and the month picker by clicking (navigation and months were opened through the address and the screenshot helper's clicks); the screenshot helper draws the bottom bar's labels cut off at the viewport's edge, while the measured layout keeps them inside it (labels at 775 to 795 px of 800); keyboard-only use and a screen reader; Stryker (step 24). *Merged as PR #87 (`3a3cb14`); CI green on the pull request and on `main` (3868 tests, 3 explicit skipped).*

### [x] Step 10. Slice: bulk pause and resume, back end (M)
- **Goal:** pause a bucket's plans or every plan at once (C12).
- **What we do (tests first):**
  - `PausePlans` and `ChangePlanPauses` through `JournalWriter`: one group, all or nothing, the first refused plan named (`planId` parameter).
  - Functions; model test (both commands, accepted and rejected); repeat of a whole group, and a part of one (`entry.id_reused`).
- **Done when:** properties: invariant 6 holds for every accepted bulk command; each pause can still be changed alone.
- **Depends on:** 1. **Agent:** `budget-ledger`.
- **Decided with the developer before the step (8 Dec 2026).** No stored shape or entry type changes: `PlanPaused` and `PlanPauseChanged` already carry `groupId` (B15). No new error code, no Web change, no package. Recommended and taken:
  - *Contracts* (`Contracts/V1/Plans`, every field documented, both answer 204): `PausePlansRequest(groupId, from, mode, occurredOn, lines, to?, note?, tags?)` with `PausePlanLine(planId, pauseId)`: one set of months, one mode and one date for every line, as C12 writes; the `pauseId` is the entry's ID. `ChangePlanPausesRequest(groupId, occurredOn, lines, note?, tags?)` with `PlanPauseChangeLine(id, planId, pauseId, from, mode, to?)`: months and mode per line, because a change replaces a pause's months and mode and "Resume all" must work on pauses written alone with different months; a line does exactly what `ChangePlanPause` does (resuming is a change that sets `to`). Note and tags are copied to every entry, as in an allocation. Application commands `PausePlans` and `ChangePlanPauses` in `Plans`. Routes `POST /v1/plans/pauses` and `POST /v1/plans/pauses/changes` (no clash with `v1/plans/{id}/pauses` and `v1/plans/{id}/pauses/{pauseId}`).
  - *Validation* (`validation.failed`): 1 to 50 lines (as an allocation); every ID of the command different, the group's included (rule `DistinctIds` at `lines`); in `PausePlans` a plan once (new rule `DistinctPlans`: with shared months a second line always overlaps); in `ChangePlanPauses` a pause once (new rule `DistinctPauses`: which change wins would depend on the order), two pauses of one plan allowed; each line's IDs not empty; mode, note and tags as in the single commands. `to` before `from` stays `plan.months_invalid` from the domain.
  - *All or nothing, first refused plan:* the writer's order of checks (a repeat; each line's rules; the entries' own rules; invariant 6), within each check the lines in request order. Every refusal caused by one line carries a `planId` parameter: `plan.not_found`, `bucket.archived`, `plan.ended`, `plan.pause_not_found`, `plan.pause_overlaps`, a line's `plan.months_invalid` in `ChangePlanPauses`, and `plan.past_period_changed` (with its `month`). Shared refusals (`entry.date_in_future`, the shared months in `PausePlans`) carry none. Overlap (B10) inside a request: each pause is checked against its plan's pauses with the request's other lines applied.
  - *Invariant 6 with a plan named:* when it refuses a command whose draft gives each entry its own parameters, `JournalWriter` checks each definition entry alone (the journal plus that entry), in order, and reports the first that alone changes a past month, with that month and the entry's parameters; when none does alone, the combined month with the first entry's parameters. Extra replays only on a refusal; the single commands give no parameters, so their answers are unchanged.
  - *Web:* no new text or `KnownCodes` entry; the `.WithParams` template of `plan.past_period_changed` uses `{month}` only and ignores `planId`. Step 11 turns `planId` into the plan's name from the list it has loaded.
  - *Repeats* (`JournalWriter`'s group rule, as for `AllocatePayment`): the whole group again with the same content answers 204 and writes nothing; the same IDs with other content, a part of a stored group, new lines under a stored group ID, and a pause ID already used (also by a single `PausePlan`, stored without a group) are `entry.id_reused` (409). A repeat is recognised before any rule (invariant 13).
  - *Invariant 6 and the single commands:* a bulk pause of a past month is refused as a single one, with the same month; a pause written in bulk can be changed or reversed alone, a pause written alone can be changed in bulk.
  - *Tests:* handler tests through the real handlers (scenario row 6: from M-1 refused naming M-1 and the plan, nothing written; M to M, Skip: two entries in one group, Car and Holiday "Skipped" in M; each per-line code with its `planId`; which line is named first; the single commands' answers unchanged; every repeat case); validator tests with rules and paths; function tests and pinned JSON of both requests; owner isolation through the Api; a raw-BSON test that a bulk entry stores `groupId`; `BudgetModelTests` with both commands, accepted and rejected, and its coverage check; CsCheck properties: invariant 6 holds for every accepted bulk command, and each pause written in bulk can then be changed alone (and one written alone changed in bulk); the model test once with `CsCheck_Time=20`.
  - *End to end:* `run-local.ps1` against `fintrack_e2e_2_step10`, offline rates; rows 1 to 7 and 10 seeded through the Api with row 6 by the bulk command (from M-1 refused with the code, `month` and `planId`, the journal unchanged; M to M, Skip: two `PlanPaused` in one group; both plans "Skipped" in M); the repeat (204, nothing added) and a part of the group (409); an open bulk pause of both plans from M+1, then `ChangePlanPauses` setting `to` = M+2 on both in one group; one of them changed alone by `ChangePlanPause`; the journal and the plans read back through the Api. No UI.
- **Result:**
  - **Built** as decided above, with the refinement below. Contracts V1 `Plans`: `PausePlansRequest` with `PausePlanLine`, `ChangePlanPausesRequest` with `PlanPauseChangeLine` (`MaxLines` = 50 on each; every field and failure documented). Application: `PausePlans` and `ChangePlanPauses` (commands, validators, handlers through `JournalWriter`), registered in `AddBudget`; `PlanRules.CheckNewPause` (the single `PausePlan`'s rules moved unchanged), `PlanParameter` and `WithPlan`. `JournalWriter`: `JournalDraft.EntryParameters` (optional, one list per entry) and the named invariant-6 refusal. Api: `PausePlansFunction` (`POST /v1/plans/pauses`) and `ChangePlanPausesFunction` (`POST /v1/plans/pauses/changes`). No stored shape, entry type, error code, Web text or package. ARCHITECTURE 4.5 describes the bulk pause as built, with a decision-log row; this plan's list of reused codes names every code that carries `planId`.
  - **Settled during the step** (raised by the implementer or the review, recommended and taken; each checked in review): the Application line types are `PausePlansLine` and `ChangePlanPausesLine` (same names as the Contracts' would be ambiguous in the Api); with `EntryParameters` the writer lists identical own-rule errors once, so a shared `entry.date_in_future` or `PausePlans`' shared `plan.months_invalid` is not repeated per line (other commands unchanged; two failing lines of one plan in `ChangePlanPauses` give one error); `ChangePlanPauses` holds a line against its plan's pauses as the request leaves them, so two lines swapping months on one plan are accepted; an ended plan is not refused by `ChangePlanPauses`, as by `ChangePlanPause` (invariant 6 guards the past). *Refines the decided block* (found in review): invariant 6 is attributed by replaying the entries with the same parameters together (a plan's lines), in the order of their first line, not each entry alone: with two lines of one plan valid only together, one entry alone named an innocent plan. The fallback (the combined month with the first line's plan) is kept as a safety net; no input reaching it was found after the change, so it has no test.
  - **Found in review** (approved with nits; all fixed here): the attribution above; the list of reused codes; a repeat test that sent a request the validator refuses; the property test now sets a random limit on the bucket in some samples, so caps between plans take part; a formatting nit.
  - **Verified:** 77 new tests (Application 43, Api 32, Infrastructure 2). Handler tests through the real handlers: scenario row 6 (from M-1 refused naming 2026-11 and Car, nothing written; M to M, Skip: two entries in one group, Car and Holiday "Skipped" in M); every per-line code with its `planId` and the first line named; check order; the single commands still answer with `month` only; every repeat case (whole group 204; other content, a part, new lines under the group, another group, a pause ID used by a single `PausePlan`: `entry.id_reused`; a repeat after the plans were reversed); a bulk pause changed and reversed alone, a single pause changed in bulk; the swap of two lines of one plan with a third plan really refused (that plan named); two lines of one ended plan refused together. Validator tests with rules and paths. CsCheck properties: an accepted `PausePlans` changes no past accrual (from rebuilt accruals, with random limits); a refusal names a plan whose single `PausePlan` is refused with the same month; each pause written in bulk can be changed alone and each single one in bulk. `BudgetModelTests` with both commands, accepted and rejected (coverage check), repeatable and held to invariant 6; once with `CsCheck_Time=20` (2 passed, 42 s; run before and after the review fix). Raw-BSON test (`groupId` in the existing element), a replay from MongoDB, owner isolation, pinned JSON of both requests, a route test. Hand mutations, each compiling and caught by the bulk pause tests: a later refused line overwriting the first (2 failures), invariant 6 naming the first line instead of the refusing plan (5), the overlap check ignoring the request's other lines (2), `planId` not added (8), a plan named twice accepted (1); files restored with hashes checked and new time stamps, then `dotnet build --no-incremental`. End to end with `run-local.ps1` against `fintrack_e2e_2_step10`, offline rates (53 checks, all passing): rows 1 to 5, 7 and 10 seeded through the Api; row 6 refused from M-1 (`plan.past_period_changed`, `month` M-1, `planId` Car, journal unchanged), then M to M, Skip (two `PlanPaused` in one group, both plans Paused with M Skipped); the repeat (204, nothing added), a part of the group and other content (409); an overlap naming the first line's plan (Holiday); an open bulk pause from M+1 resumed for both in one group (`to` M+2), then one changed alone; a single pause's ID refused in bulk and that pause changed in bulk; `DistinctPlans`, no lines; the monthly report of M with both plans skipped. The stored journal read in MongoDB: two bulk pause groups of two, one change group of two, one of one, the single entries without a group. The app was stopped with `taskkill` on its process tree rather than Ctrl+C; ports 7071, 5180 and 10000 free afterwards; the database dropped, `fintrack` untouched. Debug and Release 0 warnings; `dotnet test` (Release) 3945, 3942 passed, 3 explicit skipped. Edited files LF, `git diff --check` clean, no new characters above U+007F.
  - **Not verified:** CI (runs on the pull request); the invariant-6 fallback (no input found that reaches it); the Web side (step 11 shows `planId` as the plan's name); Stryker (step 24). The implementer reported one unexplained failure in one run of the Application tests before the review; it did not recur in about 35 runs, two full suites and two model runs here, and its test was not identified.

### [ ] Step 11. Web: bulk pause and resume (M)
- **Goal:** the actions on the Plans screen.
- **What we do:**
  - *Pause plans* on the Plans list (all, or a bucket's) with the eligible plans ticked, the months, the mode and a summary naming every plan.
  - *Resume all* on a group of pauses.
- **Done when:** scenario row 6; both widths and themes.
- **Depends on:** 10. **Agent:** `frontend-implementer`.

### [ ] Step 12. Proportional repayment, back end (M)
- **Goal:** one payment across a bucket's open loans (C13).
- **What we do (tests first):**
  - The distribution function in Domain (largest outstanding first, unit by unit).
  - Properties: the sum is exact, no line exceeds its loan, deterministic; the example of three loans of 1.00 and a payment of 2.99.
  - The preview expands `LoansOfBucket`; the model test previews it.
- **Done when:** `AllocatePayment` with the expanded lines writes one repayment per loan in one group.
- **Depends on:** 1. **Agent:** `budget-ledger`.

### [ ] Step 13. Web: proportional repayment (R)
- **Goal:** *Repay all loans of <bucket>* on the Loans screen, and the line kind in the allocation form.
- **What we do:** the action opens the allocation page with the line; the proposal shows one row per loan.
- **Done when:** scenario row 7; both widths and themes.
- **Depends on:** 12. **Agent:** `frontend-implementer`.

### [ ] Step 14. Stage 2a verification and docs (R)
- **Goal:** 2a is usable and documented.
- **What we do:**
  - Run scenario rows 1 to 11 and the offline row through the UI on an empty throwaway database.
  - GETTING-STARTED (accounts, reconciling, the monthly report, bulk pause, proportional repayment, backups); README status.
  - No Stryker yet (step 24).
- **Done when:** every row as expected, with the journal's entry count per row.
- **Depends on:** 2 to 13. **Agent:** orchestrator.

### Stage 2b: charts, goals, automatic allocation

### [ ] Step 15. Report queries over time (M)
- **Goal:** the data behind every Budget chart (13.1).
- **What we do (tests first):** each query with documented DTOs, from step 6 and step 7, and pinned JSON:
  - `GetNetWorthHistory`: points per currency and converted, gaps with reason and rate date;
  - `GetBucketHistory`: month-end available and net contributed, the month's deposits, spends, transfers in and out, borrowed and repaid;
  - `GetPlanVersusActual`;
  - `GetAllocationShares`: converted amount and share as a decimal fraction; all or nothing on rates.
- **Done when:** scenario rows 12 to 15 hold in handler tests; offline gives gaps, never values.
- **Depends on:** 14. **Agent:** `implementer`.

### [ ] Step 16. Web: charts and category colours (C)
- **Goal:** four charts that follow DESIGN 12 (C8, C11).
- **What we do:**
  - Spike first: a line with a null gap, a tooltip with the currency in `pl-PL`, palette, legend under the chart on phones. Findings in the Result note; if a requirement fails, stop and ask before any alternative.
  - `CategoryColours` (plain class, tested).
  - Report tabs: net worth (line, period selector), plan versus actual (bars, Y from zero), allocation (donut, at most eight slices with "Other"), bucket history (line, from the bucket's menu). Each has "show as table" and CSV.
- **Done when:** every chart has a table with the same figures; gaps visible; both widths and themes.
- **Depends on:** 15. **Agent:** `frontend-implementer`.

### [ ] Step 17. Goals with a date, back end (M)
- **Goal:** limit plus date gives a required monthly amount and a forecast (C16).
- **What we do (tests first):**
  - Bucket `targetMonth` (`MapOptional`, raw-BSON tests, 1b buckets unchanged); `SetBucketGoal`.
  - The forecast and required amount in Domain, with properties: rounding up never leaves the goal short; the forecast agrees with a month-by-month projection through `PlanSchedule`.
  - `goal` on the overview and buckets (additive); model test.
- **Done when:** scenario row 16 in a handler test.
- **Depends on:** 14. **Agent:** `budget-ledger`.

### [ ] Step 18. Web: goals (M)
- **Goal:** set a goal date in the limit dialog; the card shows "X a month to reach Y by <month>" and "On track for <month>" or "Not reached with the current plans".
- **What we do:** the dialog field, the card line and resource texts, with form and view tests.
- **Done when:** both widths and themes.
- **Depends on:** 17. **Agent:** `frontend-implementer`.

### [ ] Step 19. `Priority` and `RemainderPolicy`, back end (M)
- **Goal:** the inputs of automatic allocation (C14).
- **What we do (tests first):**
  - Bucket `priority` and `SetBucketPriority`.
  - The settings field and the additive `PUT` property.
  - Raw-BSON and 1b-documents tests; model test.
- **Done when:** saving unchanged settings still writes nothing; a missing field reads as `Ask`.
- **Depends on:** 14. **Agent:** `budget-ledger`.

### [ ] Step 20. Automatic and semi-automatic allocation, back end (C)
- **Goal:** the preview proposes lines from priorities (C15).
- **What we do (tests first):**
  - `AllocationPlanner` (pure); the preview's `mode` and `ask` item; the remainder policy's preselection.
  - Properties: invariant 9 (sum exact, deterministic); a better priority is never served after a worse one; debts before dues at equal priority; a tie the payment cannot cover always asks.
  - Model test: every allocation previewed in both modes.
- **Done when:** scenario rows 17 and 18 in handler tests; `AllocatePayment` unchanged.
- **Depends on:** 12, 19. **Agent:** `budget-ledger`.

### [ ] Step 21. Web: priorities and automatic allocation (C)
- **Goal:** the owner can use C14 and C15 in the browser.
- **What we do:**
  - Priority in the bucket dialog; remainder policy in Settings.
  - The allocation page gains *Propose for me*, a proposal built by priority, and the ask step (order the tied targets, preview again).
- **Done when:** scenario rows 17 and 18 through the UI; both widths and themes.
- **Depends on:** 20. **Agent:** `frontend-implementer`.

### [ ] Step 22. Database-side journal paging and a type filter (M)
- **Goal:** the Journal reads one page, not the whole journal (C19).
- **What we do (tests first):**
  - `IBudgetStore` paged read; MongoDB range query with every filter (bucket on all its fields, plan and loan with dependents, `types`); the reversal index.
  - Tests: the paged answer equals the in-memory answer of 1b on generated journals (a property against the old handler kept in the test project), owner isolation, the cursor across pages with additions in between.
  - Contract `types` additive.
- **Done when:** the pinned journal JSON unchanged except the new optional filter.
- **Depends on:** 14. **Agent:** `senior-implementer`.

### [ ] Step 23. Small Web items (R)
- **Goal:** the 1b leftovers.
- **What we do:**
  - `PlanVersionDto.supersededInSameMonth` (additive, handler test) and its label on the plan page.
  - The Journal's switch uses the server's `types` filter (drops the client-side hiding).
- **Done when:** both screens at both widths and themes.
- **Depends on:** 22. **Agent:** `implementer` (DTO), then `frontend-implementer`.

### [ ] Step 24. Mutation testing and replay timing (M)
- **Goal:** the new rules are tested where it counts; replay and reports are fast enough.
- **What we do:**
  - Stryker on Budget.Domain, Budget.Application, Budget.Infrastructure and Shared.Infrastructure (the FX code), as in 1b step 19; survivors classified and closed.
  - `ReplaySpeedTests` extended: monthly report, net-worth history over five and ten years (FX sets stored beforehand, no network), and one journal page.
  - Threshold as in 1b: a stored projection or snapshot is proposed (not built) only if a warm median at the realistic size exceeds 200 ms.
- **Done when:** recorded in `docs/plans/test-audit.md` ("Phase 2 round") and ARCHITECTURE's rule-6 paragraph.
- **Depends on:** 23. **Agent:** orchestrator (Stryker runs), `test-writer`.

### [ ] Step 25. Phase 2 verification and docs sync (R)
- **Goal:** phase 2 is closed.
- **What we do:**
  - Walk the checklist with evidence; run the whole scenario through the UI on an empty throwaway database.
  - Docs: README, GETTING-STARTED (charts, goals, automatic allocation, what is still missing), ARCHITECTURE 8 (phase 2 complete), CLAUDE.md "Current phase: 3", not planned yet.
- **Done when:** every item ticked with its evidence.
- **Depends on:** all. **Agent:** orchestrator.

## Phase 2 is complete when...

- [ ] Accounts can be created, archived only when empty, and their balances recorded and reversed; reconciliation per currency gives the difference or why it is missing, and an adjustment resolves it after a summary (C2 to C4).
- [ ] The monthly report shows income (deposits only), opening balances, spends, transfers, adjustments apart, loans opened and repaid, plan shortfalls carried over and the change in net worth, per currency and converted with rate dates; CSV export works (C7, C18).
- [ ] Historical rates are fetched once per range, stored by date and never invented: a missing one is a gap with its reason (C5).
- [ ] Bulk pause and resume write one group, all or nothing; invariant 6 holds (C12).
- [ ] Proportional repayment sums exactly and never exceeds a loan (C13).
- [ ] Net worth over time, plan versus actual, allocation and bucket history are charts with tables, gaps and category colours (C6, C8, C11).
- [ ] Goals show the required monthly amount and a forecast, never stored (C16).
- [ ] Automatic and semi-automatic allocation propose by priority, ask on a tie, and write only what is confirmed; invariant 9 (C14, C15).
- [ ] The Journal pages in the database with a type filter (C19).
- [ ] The model test covers every new command; every new stored shape has a raw-BSON test; 1a and 1b documents read unchanged.
- [ ] Mutation testing and timing recorded; no projection unless the timing requires it.
- [ ] Release build 0 warnings; `dotnet test` green locally and in CI (MongoDB 8.0).
- [ ] ARCHITECTURE, CLAUDE.md, CONVENTIONS, DESIGN, README, LOCAL-SETUP and GETTING-STARTED describe what was built.

## Deliberately deferred

- **Later:**
  - loan interest, cross-currency loans, reversing a whole group in one action, notifications;
  - a "closed month" (C9);
  - per-bucket `RemainderPolicy` (C14);
  - an `accountId` on entries (C3);
  - negative account balances.
- **Phase 3:** asset-holding accounts and their kinds, investment buckets in reconciliation, the dashed net-invested line.
- **Phase 5:** imported balances as drafts of `BalanceObserved`.
- **Phase 6:** the full JSON export with account deletion; whether one owner's data can be restored alone (a per-owner import), to be decided with it (step 2).
- **When measured:** stored projections and period snapshots (rule 6).

## Verification of the whole phase

1. Clean clone, then `pwsh scripts/check-prereqs.ps1`, `dotnet build -c Release`, `dotnet test`.
2. `pwsh scripts/run-local.ps1` on an empty throwaway database, then the scenario below through the UI only. M is the month of the run, M-1 and M-2 the two before it. Locale `pl-PL`, time zone `Europe/Warsaw`, reporting currency PLN. All amounts are invented. Rows 1 to 11 are stage 2a's (step 14).

| # | Action in the UI | Expected |
|---|---|---|
| 1 | Buckets Cushion (PLN), Car (PLN), Holiday (EUR), savings; accounts Main (Bank, PLN), Cash (Cash, PLN), Euro (Bank, EUR), Spare (Bank, PLN) | three buckets, four accounts |
| 2 | Opening balances on the 1st of M-2: Cushion 10 000,00 PLN, Car 2 000,00 PLN, Holiday 500,00 EUR | saved |
| 3 | M-2: deposit 3 000,00 to Cushion (10th), spend 1 200,00 from Cushion (20th); plans Car 500,00 PLN and Holiday 100,00 EUR from M-2; deposit 500,00 to Car with its plan (15th); M-1: deposit 300,00 to Car with its plan (15th) | Car due 700,00 (shortfall 200,00) |
| 4 | Monthly report M-2 | PLN: income 3 500,00, opening balances 12 000,00, spends 1 200,00; Car accrued 500,00, contributed 500,00, carried 0,00; net worth 0,00 to 14 300,00. EUR: opening 500,00, Holiday accrued 100,00, carried 100,00 |
| 5 | Borrow 1 500,00 PLN from Cushion to outside on the 10th of M-1; monthly report M-1 | PLN: income 300,00, loans opened 1 500,00, Car carried 200,00, net worth 14 300,00 to 13 100,00 (change -1 200,00); EUR Holiday carried 200,00 |
| 6 | *Pause plans*, all, from M-1, Skip | refused: `plan.past_period_changed` naming M-1 and the plan; nothing written. From M to M, Skip: two entries in one group; Car and Holiday "Skipped" in M |
| 7 | Borrow 500,00 from Cushion to outside in M; *Repay all loans of Cushion* 1 000,00 from outside | proposal 750,00 and 250,00; confirmed: outstanding 750,00 and 250,00, Cushion available 10 800,00 |
| 8 | Record balances today: Main 12 580,00, Cash 1 000,00, Euro 505,00 (Spare none) | PLN reconciliation: no difference, "Spare has no balance"; EUR: buckets 500,00, accounts 505,00, difference +5,00 |
| 9 | Archive Spare; reconcile again | PLN: buckets 13 600,00, accounts 13 580,00, difference -20,00, a decrease of 20,00 proposed with no bucket preselected (Unallocated (PLN) holds nothing) |
| 10 | Resolve PLN with a decrease of Cushion 20,00 (note prefilled); resolve EUR with the proposed increase of Unallocated (EUR) 5,00 | both differences 0,00; Unallocated (EUR) created with 5,00 |
| 11 | Monthly report M; export CSV | PLN: income 0,00, adjustments down 20,00 (apart), loans opened 500,00, repaid 1 000,00, Car accrued 0,00 (skipped), carried 200,00, net worth 13 100,00 to 13 580,00 (+480,00); EUR adjustment up 5,00. The CSV opens as columns with the same figures |
| 12 | Net worth over time, M-2 to M | PLN 14 300,00, 13 100,00, 13 580,00; EUR 500,00, 500,00, 505,00; converted points = PLN + EUR at each month end's rate, rate date shown (on or before the month end); the table has the same figures |
| 13 | Plan versus actual, Car | M-2 500,00 / 500,00; M-1 500,00 / 300,00; M 0,00 / 0,00 |
| 14 | Bucket history, Car | 2 500,00, 2 800,00, 2 800,00 |
| 15 | Allocation | Cushion 10 780,00 PLN, Car 2 800,00 PLN, Holiday and Unallocated (EUR) converted; shares sum to 100 % (rounded display), colours as on every chart, Unallocated grey |
| 16 | Car limit 5 000,00 (today), goal M+10 | required 200,00 a month; forecast M+4 (2 800,00 + due 200,00 + 4 x 500,00) |
| 17 | Priorities Car 1, Cushion 2; *Propose for me* 1 000,00 PLN from outside | Car plan 200,00 (shortfall), loan of M-1 750,00, loan of M 50,00; remainder 0,00; confirmed: three entries in one group |
| 18 | Cushion's priority set to 1; *Propose for me* 100,00 PLN from outside | Cushion's loan 100,00 (a debt goes before dues at equal priority); not written (cancelled). The "ask" case is covered by the property tests of step 20 |
| - | Overview | Cushion available 11 580,00 (net contributed 11 780,00, lent out 200,00 in 1 loan); Car 3 000,00, due 0,00, goal line; Unallocated (EUR) 5,00; PLN total 14 580,00 |
| - | Journal | every accepted action, nothing from refused rows; the type filter hides definition entries and balances on the server |

3. Offline: with the Api stopped, delete the stored rate sets of M-1's end from the throwaway database, then restart with `FxRates__BaseAddress=http://127.0.0.1:9/`. Net worth shows M-1's converted point as a gap with "rate unavailable" while the per-currency points stay; the monthly report of M-1 shows the currency sections and the converted summary's reason; the current total uses the newest stored rate with its date.
4. Push a branch: GitHub Actions green.
