# Phase 2 decisions (C1 to C20)

Approved with the plan on 6 Dec 2026. Index: [../stage-2-plan.md](../stage-2-plan.md). A step file names the decisions it depends on; read those, not the whole file.

Numbered **C** so they cannot be confused with D1 to D17 (1a) and B1 to B23 (1b). The ones that change the spec or DESIGN are marked **(changes the spec)** or **(changes DESIGN)**, and step 1 records them.

<a id="c1"></a>

## C1. Size and order: two stages in one plan, with a checkpoint.
- *Options:*
  - (a) one stage of about 25 steps;
  - (b) two plan files, 2b planned after 2a;
  - (c) one plan with stages 2a and 2b, and a verification step at the end of 2a.
- *Recommended: (c).* 2a gives the monthly routine first: reconcile the accounts, then read the month's report, which is what you compare with the spreadsheet. Bulk pause and proportional repayment are small and complete the plans and loans you already use. 2b holds what is new to the UI (charts) and the most complex rule work (automatic allocation), so it benefits from 2a's lessons.
- *Why one file:* the design questions of 2b (colours, navigation, `Priority`) shape 2a's contracts and the Reports page, so they are decided now; only their steps wait. The 2a checkpoint (step 14) runs its part of the scenario and syncs the docs, so the app is usable and documented at that point.
- *Rejected:* (a) gives no usable point in between. (b) would decide navigation and colours twice.
- Branches are `stage-2/NN-short-name`, numbered through both stages.

<a id="c2"></a>

## C2. Accounts: a mutable document; balances are journal entries. (changes the spec)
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

<a id="c3"></a>

## C3. Entries do not name an account.
- 4.8 compares sums per currency. An `accountId` on every money entry would turn Budget into a bank ledger (out of scope, section 9) and would add a field to every form.
- The extension point stays: a later optional `accountId` (`MapOptional`) needs no upcaster.
- *Rejected:* an optional account on deposits and spends now, which would mean a half-tracked mix that reconciliation cannot use.

<a id="c4"></a>

## C4. Reconciliation. (changes the spec)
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

<a id="c5"></a>

## C5. Historical FX rates. (changes the spec)
- *Interface:* the kernel's `IFxRateProvider` gains `GetRatesOnAsync(dates, currencies)`, the rates in force on each date. The rate on a date is the stored set with the newest rate date on or before it.
- *When a date counts as covered:* only when the stored sets are known to be complete up to it, so a set stored by a current-rate fetch never stands in for days published after it (found in review of step 1: a set of Friday 27 Mar would otherwise answer for 31 Mar). The 7-day window bounds only the gap accepted for days without publication (weekends, holidays, Easter's 4 days). Step 7 settles the exact rule with the developer, including whether fetched ranges must be recorded (that would add stored data).
- *Fetching:* missing dates are fetched in **one** request of Frankfurter's time series (`/v1/{start}..{end}?base=EUR&symbols=...`, at most the existing 5 s time-out). Every returned day is stored as its own set in `ref_fx_rates`, keyed by (base, date) with the unique index it already has, so **the stored format does not change**. Phase 3's daily value history (5.7) reuses these sets.
- *A historical set is final:* it is never fetched again. Today's rule ("fetched today", the newest-stored fallback) stays only for current totals.
- *Never invent a value (13.4):* a historical date that is not covered and cannot be fetched (offline, time-out, a bad answer) is a gap with `fx.rate_unavailable`. It never falls back to a later or much older set. Each converted point carries its rate date.
- *Rejected:*
  - one request per month end: 60 requests for five years, each up to 5 s offline;
  - a backfill at start-up or on a timer: the app is not always running, and a timer adds a job for something on-demand covers.

<a id="c6"></a>

## C6. Reports by replay: month-end checkpoints in the one state builder.
- *Checkpoints:* `BudgetState.ReplayMonthEnds(buckets, journal, today, from, to)` (Domain) runs the same `Apply` once in replay order and keeps the state after the last entry of every month. Replay order starts with `OccurredOn`, so a checkpoint equals replaying the entries dated up to that month's end; a property test pins that.
  - Cost: one replay. 1.5 ms in memory at the realistic size; reading the journal stays the main cost.
  - The current month's point is today's.
- *Plans per month:* `PlanSchedule.StandingAt(plan, month)` gives what the month accrued, what was contributed in it (deposits and transfers linked to the plan, dated in the month) and the shortfall carried out of it. Accruals come from today's definitions: invariant 6 guarantees they are the same as they were at the time, except a plan created with a past start (its catch-up months) and, in a bucket with a limit, a money entry dated in the past or the reversal of one (it changes `NetContributed` and so the cap of later months), which count as known today (wording refined in step 6).
- *"As known today":* reports include every correction. A backdated entry changes a past month's report, as section 3 says for projections. Each report says so in a caption.
- *Where the code lives:* Domain (checkpoints, plan standing at a month); Application (report handlers, FX conversion); Contracts V1 `Reports` namespace (queries and DTOs, every field documented, since they are the future agent tools).
- *Rejected:*
  - replaying the journal once per month: 60 replays per request for no gain;
  - stored month-end snapshots (C9).

<a id="c7"></a>

## C7. The monthly report.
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

<a id="c8"></a>

## C8. Charts: MudBlazor 9.13, no new package. (changes DESIGN)
- *Checked in the installed package's documentation:*
  - `ChartType.Line` and `Timeseries` with `ConnectNullPoints = false` draw a gap at a missing point;
  - `Bar`, `StackedBar` and `Donut` exist;
  - `ChartPalette` takes the category colours;
  - `TooltipTitleFormat`, `TooltipSubtitleFormat` and `YAxisToStringFunc` format tooltips and the axis;
  - `YAxisRequireZeroPoint` starts bars at zero.
- *Not supported:* a dashed series. DESIGN 12's dashed line is net invested on the portfolio chart (phase 3), so Budget does not need it. In phase 3 it is a CSS `stroke-dasharray` on that series, which DESIGN 2 allows.
- *Doubles for drawing only:* chart values are doubles, used only for drawing. Every figure a reader takes comes from the table ("show as table", DESIGN 10) and the tooltip, both formatted by `MoneyFormatter` from the DTO's decimals.
- Step 16 starts with a spike: if tooltips cannot carry the currency code in the owner's format, the tooltip shows the month and the table gives the figure. Any chart library would still need your approval (DESIGN 2), and none is proposed.

<a id="c9"></a>

## C9. Period snapshots: not built; recorded as defined. (changes the spec)
- The spec names them in section 8 without defining them. The only reading that fits the architecture is a stored month-end state used as a replay starting point, which is a stored projection (rule 6, invariant 10).
- C6's checkpoints give the same figures in memory, and step 19 shows no need, so they fall under the projection trigger: built only when measured replay requires it, with a test that snapshot equals replay. ARCHITECTURE 8 says so.
- A related idea, a "closed month" that refuses backdated money entries after a reconciliation, would be a new rule. Recorded under "Later", not phase 2.

<a id="c10"></a>

## C10. Navigation: Reports, and a "More" item on phones. (changes DESIGN)
- *Desktop:* the drawer lists every item: Overview, Buckets, Plans, Loans, Reports, Journal, Settings. Accounts live under Buckets as a tab ("Buckets | Accounts"); Reconcile is a page reached from the Accounts tab and from the Overview.
- *Phones:* a seventh item does not fit 360 px (DESIGN 8). The bottom navigation becomes five items: Overview, Plans, Journal, Reports and **More**. More opens a sheet with Buckets, Loans and Settings, and later Investments.
- This settles DESIGN 8's open "seventh item" now instead of in phase 3.
- *Rejected:*
  - a scrolling bottom bar (hidden items);
  - Reports only as a link from the Overview (no direct way back);
  - dropping Loans from the bottom bar without a More.

<a id="c11"></a>

## C11. Category colours. (changes DESIGN)
- *Assignment:* the Web app assigns DESIGN 4's first seven colours to the **active user buckets in creation order** (UUIDv7 order, from `GetBuckets`). Every chart and the overview card marker use the same assignment.
- *Grey:* `Unallocated` and "Other" (an eighth bucket onwards) are grey `#999999`.
- *What can change it:* only archiving or unarchiving, which are rare, deliberate acts.
- *Rejected:*
  - a colour per bucket stored in the document: a new user setting and form for a display matter;
  - counting archived buckets: slots would be used up by buckets never shown.

<a id="c12"></a>

## C12. Bulk pause and resume: one group, no `BatchId`. (changes the spec)
- *Pause:* `PausePlans` takes the scope chosen in the UI (a bucket's plans or every plan) as an explicit list of `{ planId, pauseId }` with `from`, `to?`, `mode`, `occurredOn` and a `groupId`. It writes one `PlanPaused` per plan in one commit.
- *Group:* B15's `GroupId` already means "entries of one user action", so a separate `BatchId` would be a second name for the same thing. 4.5 is updated.
- *All or nothing:* the command writes exactly the confirmed list, or nothing with the first plan's code. For example `plan.past_period_changed` or `plan.pause_overlaps`, with a `planId` parameter added.
- *What the UI offers:* only plans that would accept the pause (active, not ended, no overlapping pause in the months), all ticked.
- *Resume:* `ChangePlanPauses` resumes or changes several pauses in one group. Each pause can still be changed on its own (4.5).
- *Rejected:* skipping refused plans silently (DESIGN 1.6: what is written is what was confirmed).

<a id="c13"></a>

## C13. Proportional repayment: an allocation line, not a new command.
- A preview line kind `LoansOfBucket { lenderBucketId, amount }` expands into one loan line per open loan of that lender. The command is the existing `AllocatePayment` with the confirmed per-loan lines, so B16 holds unchanged: what is written is what was confirmed.
- *Weights:* each loan's outstanding principal, largest first.
- *Rounding:* each share is cut toward zero at the currency's precision, then the remaining minor units go one at a time to the loans in that order, skipping a loan already at its outstanding principal.
  - Plain `Money.Split` is not enough. Three loans of 1.00 with a payment of 2.99 split 0.99 each and put 0.02 on the first, which is 1.01 against 1.00 owed.
  - The lines sum exactly to the payment and none exceeds its loan (property tests).
- *Payment above the total outstanding:* the line is capped at the total (`LoanOutstanding`) and the remainder is chosen as in 1b.
- *Entry points:* *Repay all loans of <bucket>* on the Loans screen, and a line kind in the allocation form.
- *Rejected:* a separate `RepayLoansProportionally` command, a second write path for repayments.

<a id="c14"></a>

## C14. `Priority` and `RemainderPolicy`. (changes the spec)
- *`Priority`:* an optional bucket field (`MapOptional`, a whole number 1 to 99, 1 first), as 4.1 says, set with `SetBucketPriority`. It shapes only a proposal: never a balance, a past period or what is written. So it needs no history and is not an entry.
- *`RemainderPolicy`:* one **owner setting**, `Ask` by default. `budget_settings` gains an optional field, and `PUT /v1/settings` an optional property with the default `Ask`, so it is additive.
  - Values: `Ask`, `ExtraDeposit` (the bucket with the best priority and room left), `RepayLoan` (the oldest open loan), `Prepay` (the plan with the best priority).
  - It only preselects where the rest goes in a preview.
- *Per-bucket policy* is deferred: no meaning was found for a bucket's own remainder that the global choice does not cover.
- *Rejected:* `Priority` as a journal entry like the limit. The limit changes what months accrue; a priority changes nothing replayed.

<a id="c15"></a>

## C15. Automatic and semi-automatic allocation: the engine still writes nothing.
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

<a id="c16"></a>

## C16. Goal with a date: a bucket field and a computed forecast. (changes the spec)
- *Target:* optional `targetMonth` on the bucket (`MapOptional`), set with `SetBucketGoal` (or cleared). It needs a limit in force today (`goal.limit_required`) and a month not before the current one (`goal.month_past`). The target amount is the limit, so a goal is "limit plus date" (4.6) without a second amount.
- *Computed, never stored:*
  - `requiredMonthly`: (limit minus `NetContributed`) divided by the months from the current one through the target, rounded up to the minor unit, never below zero;
  - `forecastMonth`: the first month in which `NetContributed` + `DueNow` + the plans' future accruals (pauses and the limit cap included, from today's definitions) reach the limit, or `null` when the plans never get there.
- *Invariant 6:* the goal date changes no accrual, so no past month can change, and it is not an `IDefinitionEntry`.
- *Rejected:* a `GoalChanged` journal entry. A new type touches the mapping, `Apply`, dependencies, reversal and the Journal for a value that no replayed figure depends on.

<a id="c17"></a>

## C17. Backups and export.
- *Phase 2 gets:*
  - `scripts/backup-local.ps1`: `mongodump` of the database into a dated folder outside the repository. It finds MongoDB Database Tools in their default folder or on PATH, keeps the last N backups, and has a `-Restore` mode with a confirmation.
  - GETTING-STARTED: how to run it from Windows Task Scheduler (2.4's "scheduled mongodump").
  - CSV export of every report (13).
- *Placed early (step 2):* it is cheap and protects the data you already keep in the app.
- *Deferred:* the full JSON export of an owner's data, to phase 6 with account deletion (2.5). Without an import it adds little to a dump, and the stored format is already documented and pinned.
- *Rejected:* a backup inside the Function App (a long-running job, rule 1).

<a id="c18"></a>

## C18. CSV format.
- *Built in the Web app* from the report DTOs: a rendering, no arithmetic. RFC 4180, UTF-8 with a BOM, one header row from the resource texts.
- *Amounts:*
  - without grouping and without the code;
  - a `currency` column beside each amount;
  - the owner's decimal separator;
  - fields separated by `;` when that separator is `,`, otherwise `,`. Excel in `pl-PL` then opens the file as columns.
- *Dates and months:* ISO (`yyyy-MM-dd`, `yyyy-MM`).
- *Rejected:* a server `?format=csv`, a second response format for the Api to pin.

<a id="c19"></a>

## C19. Database-side journal paging and a type filter.
- *Store:* `IBudgetStore` gains a paged read: filters, a cursor (the replay position already in `JournalCursor`, decision log) and a limit, as a range read on the `replay_order` index. The reversals of the page's entries come from a second read on `reversedEntryId` (a new index).
- *Type filter:* `GetJournal` gains an optional `types` filter (additive), which replaces the client-side switch.
- *Scope:* the journal page stops loading the whole journal. The state loader is unchanged.
- *Contract:* the 1a cursor was designed for this, so nothing changes for clients.
- *Agent:* `senior-implementer` (store contract and MongoDB query).
- *Rejected:* keeping it in memory. It works today, but it was planned since 1a, the cost grows with every entry, and it is the natural place for the type filter.

<a id="c20"></a>

## C20. No new package.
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
