# Phase 2 decisions (C1 to C28)

C1 to C20 approved with the plan on 6 Dec 2026. C21 to C27 (the Accounts context, inserted before stage 2b) added and approved on 13 Dec 2026. C28 (more currencies) added and approved on 25 Dec 2026. Index: [../stage-2-plan.md](../stage-2-plan.md). A step file names the decisions it depends on; read those, not the whole file.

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
- Step 24 (numbered 16 before the 13 Dec revision) starts with a spike: if tooltips cannot carry the currency code in the owner's format, the tooltip shows the month and the table gives the figure. Any chart library would still need your approval (DESIGN 2), and none is proposed.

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
- *Refined in step 25:* the forecast does not count prepayments twice, is capped by the projected `NetContributed` and bounded to 1,200 months (ARCHITECTURE 4.6, "as built").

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
- *Approved 25 Dec 2026:* one exception, `Microsoft.Playwright`, for a test project only (C29). Nothing the app ships changes.

<a id="c21"></a>

## C21. Two linked ledgers: Budget says what money is for, Accounts says where it is. (changes the spec)
- *Budget = the allocation ledger.* Buckets, plans, loans and their journal, unchanged. C3 holds for phase 2: no Budget entry names an account. C25 says when the optional `accountId` that C3 reserved arrives, and for which entries.
- *Accounts = the money ledger*, its own context (C22).
  - Phase 2: accounts and observed balances (`BalanceObserved`).
  - `[Later]` (phase 5a, C26): account transactions, entered by hand or imported from a bank; transfers between own accounts; spending categories.
- *The link is drafts (rule 13).* An account transaction assigned to a bucket proposes a Budget `Deposit` or `Spend` draft. Only the owner's confirmation writes it. Reconciliation compares the two ledgers (C4, C24).
- *Section 9 changes.* "Day-to-day expense tracking" and "bank import" move from out of scope to `[Later]`: balances first (phase 5 drafts of `BalanceObserved`), then transactions. Trading or withdrawals through APIs stay out of scope.
- *Readers.* Investments (`Location` of a holding, 5.1) and later Insights (12) read Accounts only through `Accounts.Contracts` (2.6).
- *Why:* each ledger answers one question, so neither replay mixes the two, and Budget never has to be rebuilt to add bank data.
- *Rejected:*
  - one ledger with an account on every Budget entry. Every form would ask for an account. A transfer between two buckets in the same bank would need an account on both sides for a movement that did not happen in the bank. Budget would become the bank ledger that C3 kept out;
  - expense tracking inside Budget as buckets. Spending categories are not savings goals; as buckets they would join allocation, limits and the overview.

<a id="c22"></a>

## C22. An Accounts context now, before stage 2b. (changes the spec)
- *Projects:* `src/Accounts/FinTrack.Accounts.Domain`, `.Application`, `.Contracts`, `.Infrastructure`, with the same rules as Budget (2.1, rule 3).
- *Ledger `accounts`:*
  - `accounts_accounts`: the `Account` document, the shape of `budget_accounts`;
  - `accounts_journal`: `BalanceObserved` and `Reversal`, with Budget's stored shapes, stable names and `replay_order` index;
  - `accounts_ledger_heads`, `accounts_outbox`, `accounts_processed_events`, created by the kernel's ledger registration. The outbox stays empty until the money ledger.
  - *Same shapes, element for element* (`schemaVersion: 1`): the migration copies documents verbatim (C23), and a raw-BSON test pins that.
- *Behaviour moves unchanged* (steps 3 and 4 as built):
  - `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount`, `RecordAccountBalances` and `GetAccounts` keep their rules, codes and JSON;
  - `AccountsState` (Domain) replays the observations (`AccountBalanceOn`);
  - `AccountsStateLoader` reads version, accounts, journal, version (rule 7).
- *New because Budget's `ReverseEntry` no longer sees observations:*
  - `ReverseBalanceObservation` (`POST /v1/accounts/balances/reversals`, the body of `POST /v1/journal/reversals`);
  - `GetAccountBalanceHistory` (`GET /v1/accounts/{id}/balances`): an account's observations, newest first, each with its reversal;
  - `GetAccountBalancesOn(asOf)`: a contract query with no route, answering every account with its balance on `asOf` and its date.
- *Owner settings:* Budget owns them (section 3). Accounts sends `GetOwnerSettings` (`Budget.Contracts`) for "today", so `settings.not_found` answers as before.
- *Reconciliation stays in Budget.* `GetReconciliation` sends `GetAccountBalancesOn(asOf)` and never reads `accounts_*`.
  - Each ledger is read at its own version; no transaction spans contexts.
  - A write that lands between the two reads shows on the next read. Reconciliation is advisory, and its proposal is confirmed through `AddAdjustment`, which checks Budget's own invariants.
- *Contracts:*
  - Routes do not change. The functions move to `src/Api/FinTrack.Api/Accounts/`, and the DTOs to `FinTrack.Accounts.Contracts.V1` with identical JSON (the pinned tests do not change).
  - Budget's V1 journal keeps `JournalEntryType.BalanceObserved`, which is never returned again (2.6: a removal is a `V2`). A `types` filter naming it matches nothing.
  - Budget's V1 journal also keeps `JournalEntryDto.AccountId`, null for every entry until C25 stage 3. It keeps its meaning: the account an entry names.
- *Error codes:* the `account.*` strings move to `AccountsErrorCodes` unchanged. Accounts reuses `entry.not_found`, `entry.already_reversed`, `entry.not_reversible`, `entry.id_reused`, `entry.date_in_future` and `settings.not_found`, so the Web texts do not change.
- *Investments:* a holding's `Location` (5.1) is an account ID from `Accounts.Contracts`. The asset-holding kinds (`Exchange`, `Wallet`, `Broker`) join Accounts in phase 3.
- *Agents:*
  - The project agent `budget-ledger` is renamed `ledger` and covers every journal-backed context: Budget and Accounts now, the money ledger and the Investments journals later. It may also move ledger types into the kernel when a step says so. Decided with the developer on 13 Dec 2026, recorded in step 15.
  - The extraction, the switch and the migration (steps 16 to 18) go to `ledger` on Opus, because they are ledger work that needs its conventions: write path, mappings, raw-BSON tests, replay proof. Later Accounts write work goes to `ledger` on Sonnet. `senior-implementer` stays for work outside the ledgers.
- *Why now:*
  - the data is small: a few accounts and observations per owner;
  - step 30 (journal paging) and phase 3 (`Location`) would otherwise be built on Budget's accounts and then moved;
  - a later move means a larger migration and a second one for paging.
- *Rejected:*
  - moving Accounts later (the reasons above);
  - keeping accounts in Budget and growing the money ledger there (C21);
  - one collection read by both contexts (rule 3).

<a id="c23"></a>

## C23. A one-time migration out of Budget: a recorded exception to rule 5. (changes the spec)
- *What moves, per owner:*
  - every `budget_accounts` document goes to `accounts_accounts`;
  - every `BalanceObserved` in `budget_journal`, and every `Reversal` whose `reversedEntryId` is one of them, goes to `accounts_journal`.
  - The documents are copied verbatim: the same `_id`, `ownerId`, `schemaVersion`, `recordedAt`, `occurredOn`, `groupId` and every other element. Then they are deleted from the Budget collections.
- *Why this exception is acceptable:*
  - Rule 5 (invariant 3) exists so that history cannot be rewritten or lost. Here no entry's content changes and none is lost: each entry moves to the ledger that owns it from now on.
  - The justification is the same as for 2.2's engine migration: it is explicit and one-time, recorded in `docs/DECISIONS.md`, proven by replay and preceded by a backup.
  - No command ever deletes an entry. The migration is a tool, not a feature of the app.
- *Reversals that reference a moved entry move with it.* An observation has no other dependents (C2). The closure check below is a guard, not an expected case.
- *Closure, checked first; for that owner nothing is written otherwise:*
  - no remaining Budget entry references a moved ID;
  - every group of a moved entry holds only moved entries;
  - every moved observation's account is among the moved accounts;
  - the target collections hold nothing for the owner, or exactly the moved documents (a repeated run after a crash before the deletes, which the transaction makes impossible but the check still covers).
- *One transaction per owner* inserts into `accounts_*`, deletes from `budget_*`, raises Budget's `LedgerHead.Version` by one (checked for the version read) and creates Accounts' head at version 1. An owner with nothing to move gets no write.
  - *Why raise Budget's version:* rule 7. Every change to a context's collections goes through its head, so a concurrent loader reads again and `backup-local.ps1`'s head check sees the change. The value has no other meaning.
  - *Owner scoping and the transaction are part of this exception* (rule 9, 2.3, invariant 12, rule 7). The tool lists the owner IDs across all owners, then reads and writes everything per owner under that owner's ID; it reads and deletes raw BSON outside the typed collections; and its single per-owner transaction spans Budget's and Accounts' collections and heads. ARCHITECTURE 2.3 and invariant 12 record it as the third exception to owner scoping.
- *Running it:*
  - A dry run is the default. It prints per owner the counts (accounts, observations, reversals) and each check's outcome, never amounts, names or account IDs (2.7).
  - `--database` has no default. `--apply` needs `--backup <folder>`, a backup made by `backup-local.ps1` whose marker names the same database and whose recorded ledger heads equal the current ones. That proves the backup is of this exact state; the marker gains the heads in step 18, an additive change.
- *Proof:*
  1. *In the tool:*
     - the remaining Budget documents are byte-identical;
     - Budget's state for today (every bucket's figures, loans, plans) is equal before and after;
     - every account's balance on every observed day, and its latest, is equal between the source (read with the Accounts mapping) and the target;
     - every moved and remaining document passes strict reading;
     - a second run reports nothing to move and writes nothing.
  2. *Across versions:* `scripts/dev/api-fingerprint.ps1` records the answers of the GET routes from the build before the extraction and compares them with the build after the migration. The routes are settings, overview, buckets, plans, loans, accounts, reconciliation on every observed day, the monthly reports, and the journal without observations. The answers must be equal.
- *The window between steps 17 and 18:*
  - From step 17 on, Budget's strict journal reading refuses the unknown type `BalanceObserved`. An unmigrated database therefore answers Budget reads with 500 and can never be written wrongly.
  - The developer keeps using the build before step 17 (the merge of step 16, recorded in step 17's Result note) until step 18 is merged. Then: back up, fingerprint, dry run, apply, fingerprint again.
- *Who touches what:* only the developer runs it on `fintrack`. Agents use `fintrack_e2e_*` databases.
- *Lifetime:* the tool stays in the repository until phase 6, because the repository is public and anyone who used stage 2a needs it. GETTING-STARTED says how to run it.
- *Where:* a console project, `src/Tools/FinTrack.Tools.Migrate`, with the verb `accounts-from-budget`.
  - It is a new project: a guard role `Tool` that may reference `MongoDB.Driver`, `Shared.Infrastructure` and each context's Infrastructure, and that nothing references.
  - Its tests go in `tests/FinTrack.Tools.IntegrationTests`.
- *Rejected:*
  - a mongosh script (no replay proof);
  - migrating lazily inside the Api (a runtime switch, which 2.2 forbids);
  - leaving the entries in Budget and ignoring them (two copies, one stale);
  - an upcaster (the stored format does not change; only the collection does).

<a id="c24"></a>

## C24. Home accounts, groups of linked accounts, and an account purpose. (changes the spec)
- *Home accounts:* a bucket gains an optional `homeAccountIds`, a set of the accounts where its money is (`MapOptional`, written only when not empty).
  - `SetBucketHomeAccounts(bucketId, accountIds)` sets them; an empty list clears them. It is a document edit under Budget's ledger version, like `priority` (C14): it changes no replayed figure, so it has no history.
  - *Checks:*
    - each account belongs to the owner (`account.not_found`), is active (`account.archived`) and is in the bucket's currency (`account.currency_mismatch`);
    - the accounts are distinct (`validation.failed`, rule `DistinctAccounts`), at most 10;
    - savings buckets and `Unallocated` only. An investment bucket is refused with the new code `bucket.home_accounts_not_allowed` (422); phase 3 decides it with `Location`;
    - an archived bucket is refused (`bucket.archived`).
  - Budget reads the accounts through `GetAccounts` (`Accounts.Contracts`).
  - An account archived later stays in the set, and reconciliation treats it like any archived account: counted only on a day it held money (step 4). Two ledgers cannot prevent that race, and it breaks no invariant.
- *Today's assignment for past days.* Reconciliation on a past day uses today's home accounts, as it uses today's archived status (step 4). The page says so. A history of assignments is not kept.
- *Purpose:* an account gains an optional `purpose`, `Savings` or `Spending`.
  - The field is written only when it is `Spending`, so a missing one reads as `Savings`.
  - `CreateAccount` gains an optional `purpose`, and `SetAccountPurpose` changes it.
  - A spending account holds day-to-day money. What it holds beyond its buckets is unbudgeted money, not an error.
- *Reconciliation per currency, refining C4 (additive):*
  - *Groups.* The counted buckets and accounts (C4 and step 4: active, or archived and holding money on `asOf`) are the nodes, and home-account links are the edges. A group is a connected component with at least one link. For example, a bucket at A and B and another bucket at B form one group of two buckets and two accounts.
  - *The rest* is the counted savings-purpose accounts that no counted bucket names, plus the counted buckets without a counted home account.
  - *Unlinked spending accounts* are wholly unbudgeted.
  - *Each group, and the rest,* has a buckets side, an accounts side and raw = accounts - buckets. The all-or-nothing rule of a missing balance applies per part.
    - In a group with a spending account, a positive raw is `unbudgeted`, and a negative raw is the difference (the buckets' money is missing).
    - Otherwise the difference is raw.
  - *The currency row keeps its fields, as totals:*
    - `bucketsAvailable` and `accounts` cover everything counted;
    - `difference` is the sum of the parts' differences. It is null, with that part's reason, when any part has none: a missing balance, or `reconciliation.no_accounts` when the rest holds buckets but no account (refined in step 21: not when all of them are empty and the currency has an account; the rest's difference is then zero). This is all or nothing, as in C4;
    - new: `unbudgeted` (zero when there is none) and `groups`. Each group has `bucketIds`, `accountIds` (as built in step 21: `accounts`, the rows with their balances), both sides, `difference?`, `unbudgeted`, `reason?` and `proposedAdjustment?`;
    - added in step 22: `rest` (always present) with the rest's `bucketIds`, `accounts`, `bucketsAvailable`, `difference?` and `reason?`; its proposal stays the row's `proposedAdjustment`;
    - `proposedAdjustment` is the proposal for the rest.
  - *Backward compatibility:* with no home accounts and no spending accounts, every existing field keeps its step-4 value. A property test checks this against the step-4 handler.
  - *A group's proposal* targets the group's `Unallocated` when that bucket is in the group, otherwise the group's only bucket, otherwise nothing (the owner picks one of the group's buckets).
    - A decrease is preselected only when step 4's trial passes.
    - It is confirmed through `AddAdjustment`, unchanged.
- *Rejected:*
  - one home account per bucket (a cushion split over two banks is common);
  - amounts per bucket and account now (C25);
  - leaving spending accounts out of reconciliation (their shortfall against their buckets is exactly the error to catch).

<a id="c25"></a>

## C25. Exact amounts per bucket and account: derived later, in three stages. (changes the spec)
1. *Now:* home accounts (C24) give groups, not amounts.
2. *With the money ledger (C26):*
   - A Budget entry written from an account transaction (a confirmed draft) keeps a link to that transaction, an optional field.
   - Per-bucket, per-account amounts are derived at read time from those links.
   - An own-account transfer, such as a cash withdrawal, names the bucket whose money moved (an optional `bucketId` on the Accounts entry).
3. *Then:* Budget entries without a transaction carry the optional `accountId` that C3 reserved. These are bucket transfers, loans between buckets and adjustments.
   - The account is asked for only when the source bucket spans several accounts.
   - A one-time opening placement covers the history before linking. Its entry type is decided then.
- All of these are additive optional fields (`MapOptional`), with no upcaster. Budget's replay is unchanged.
- Per-account amounts are a read across both ledgers through their contracts, never stored (rule 6).
- *Rejected:*
  - placement snapshots, where the owner enters how much of each bucket sits in each account on a date. That is a second truth that drifts with every entry, has to be entered again and again, and goes against rule 6;
  - an account on every Budget entry (C21).

<a id="c26"></a>

## C26. When the money ledger comes: phase 5a, after Investments.
- *Decided:* option (b), chosen by the developer on 13 Dec 2026.
- *Options:*
  - (a) right after phase 2, as its own phase before Investments;
  - (b) after Investments, as the first part of phase 5: 5a, the money ledger (account transactions by hand, own-account transfers, categories, the transaction-to-draft link); 5b, the connectors, bank import included.
- *Recommended: (b).*
  - Investments is the next stated goal, and it needs only accounts, which exist after step 17.
  - Bank import is an integration, so it lands on a ledger that is ready for it.
  - Phases keep their numbers (section 12 says "phase 7", the agents refer to phases, and so on).
- (a) fits if tracking day-to-day spending matters more to you now than crypto. It delays Investments by a whole phase.
- Either way, nothing of it is in phase 2. Section 8 records the choice in step 15.

<a id="c27"></a>

## C27. Extension points recorded, not built.
- *External account ID* (an IBAN or an aggregator's ID): an optional field on `Account`, unique per owner among active accounts. Imports use it to find the account.
- *Auto-confirm for imported balances,* per connector (section 6 already allows "per-connector auto-confirm").
- *A balance recorded only when it changes:* an imported balance equal to the latest one writes nothing; a manual one is always written.
- *Account transactions, categories and the transaction-to-draft link* (C21, C25).
- Each is additive to the stored shapes of phase 2, and none is built in phase 2.

<a id="c28"></a>

## C28. More currencies; a missing rate concerns one currency only. (changes the spec)
- *Currencies:* 12 more, 15 in total: CZK, DKK, HUF, RON, SEK, GBP, CHF, NOK, JPY, CAD, AUD, CNY. All have 2 decimals except JPY (0). Checked against Frankfurter on 25 Dec 2026: each is published on every publication day since its first one (4 Jan 1999; CNY 13 Jan 2000). Any of them can be a bucket's, an account's or the reporting currency.
- *A code is never removed.* Stored entries are read strictly (2.2). A currency that is no longer published stays registered; its amounts stay correct in their own currency.
- *Not published is not a bad answer.* Frankfurter silently leaves out a currency it has no rate for. Today one absent currency refuses the whole answer, so CNY would make every range starting before 13 Jan 2000 fail for PLN too, and one retired currency would stop all new rates. Now the day is stored without it, and only that currency is missing. A value that is present but malformed, or a day with no asked currency at all, still refuses the whole answer.
- *What was asked is recorded on the set:* an optional element `notPublished` in `ref_fx_rates` with the codes asked and not returned, written only when there are any. For each currency a set then has a rate, or says "not published" (a final gap, no request), or says nothing: never asked, so it is fetched. Sets stored before this step need no upcaster, and `ref_fx_rate_ranges` keeps its meaning (which days were published, the same for every currency).
- *A stored rate is final (refines C5's "a historical set is final"):* a time-series fetch may add missing currencies to a stored set, never change a stored value. It is one atomic update per set in which stored values win, so concurrent fetches and repeats give the same result. The current-rate path still replaces the latest rate date's set, as before.
- *Current rates:* today's set is used when it knows both currencies; otherwise one request, whose answer is recorded, so a retired currency does not cause a request on every call. A currency missing from the newest set has no current rate: the converted total is left out with `fx.rate_unavailable`. An old rate of a retired currency is not used.
- *All or nothing per date* (`GetRatesOnAsync`) stays. A report asks for the union of the currencies it needs, so a currency would also leave gaps on days outside its published years when it holds nothing there. For the 15 that means only CNY before 2000; the step that meets the first retirement decides about the rest.
- *Web:* one ordered list (PLN, EUR, USD, then by code) for every screen, still in a `MudSelect`: 15 rows scroll easily, a select opens no keyboard on a phone and can never be empty. A searchable field, as for time zones, is worth it only for a much longer list. The entry form offers `Unallocated` only for the reporting currency and the currencies of the owner's buckets, because 15 "Unallocated" rows would hide the buckets.
- *Rejected:*
  - the asked currencies on each recorded range, with a missing element read as PLN and USD: a second place to judge per currency, a rule that remembers history, and no help for current-rate sets, which have no range;
  - a one-time backfill or deleting the stored sets: a migration for public data that is fetched on demand anyway;
  - falling back to a retired currency's last rate: it would pass for a current one for years;
  - INR, KRW, BRL, MXN (left out by the developer, 25 Dec 2026), HKD, SGD, NZD, TRY, IDR, MYR, PHP, THB, ZAR, ILS: published, but not needed now; each is one registration line, one list entry and one text later;
  - ISK: published, but with a gap from 2008 to 2018;
  - UAH, TWD, SAR: Frankfurter has no rates, so they would need a second provider. RUB and BGN are no longer published (Bulgaria uses EUR);
  - crypto as currencies: assets of phase 3 (5.1).

<a id="c29"></a>

## C29. An end-to-end suite with the Playwright library; one new package, for tests only. (approved 25 Dec 2026; changes the spec)
- *Question:* until now each step's UI was checked by Claude with `screenshot.mjs`, and at the end of a stage the scenario was clicked through again. That costs tokens every time and leaves no test behind. CI publishes the trimmed Web app but never starts it.
- *Two kinds of QA* (agreed with the developer on 25 Dec 2026):
  - a regression suite that runs without Claude: scenario rows 1 to 21, the offline check and about 10 UI behaviour tests. Weekly in CI, on demand and at the end of a stage; never a required check, so a browser fault cannot block a merge;
  - exploratory QA by Claude, with a limit on charters and tokens, at the end of a stage or on request (step 33).
- *Options for the tool:*
  - (a) `Microsoft.Playwright` with our own fixture;
  - (b) the same plus `Microsoft.Playwright.Xunit.v3`;
  - (c) `screenshot.mjs` grown into a test runner, without a package;
  - (d) Playwright's own test runner in TypeScript.
- *Recommended: (a).*
  - The suite needs its own fixture anyway: it starts the Api, the Web app, the rate stub and a database.
  - (b) mainly saves opening a browser context per test, a few lines. It adds two packages, is built against xunit.v3 1.0.1 while the repository uses 4.0.4 on Microsoft.Testing.Platform, and nobody has checked that they work together here. The waiting assertions are in the base package.
  - (c) would mean writing the waiting, tracing and request interception that Playwright has. (d) brings npm packages and a second test language into a C# repository.
- *Licence:* `Microsoft.Playwright` 1.66.1 is MIT (package metadata on nuget.org, 25 Dec 2026). Its declared dependencies are `Microsoft.Bcl.AsyncInterfaces`, `System.ComponentModel.Annotations` and `System.Text.Json`; the CI job Licences checks them. The package carries a Node.js driver, used only by the tests and never published with the app.
- *Browser:* the installed Edge (Windows) or Chrome (the CI runner), through Playwright's `Channel`. No browser download, on the developer's machine or in CI. Given up: the browser's version is not pinned, which for a weekly check is also a gain.
- *Relation to C20:* C20 holds for the app and everything it ships. This is one new package for one test project, decided on its own, as CONVENTIONS asks for any new package.
- *New project:* `tests/FinTrack.E2E.Tests`, which references no project under `src/`.
- *Target:* the published apps, served by a small server inside the test project (ASP.NET Core from the SDK, no package) with `index.html` for deep links. The Api's address is given by answering `/appsettings.json`; the Api allows that origin with Core Tools' `--cors`.
- *Rates* come from a local stub with invented values, so converted figures are the same in every run.
- *Safety:* the suite creates its own `fintrack_e2e_suite_*` database, cannot be given another name, and checks before its first write that the Api really uses it (step 32b).
- *`screenshot.mjs` stays* for the layout pictures of Web steps: it needs no publish and no build (step 32d).
- *Rejected:*
  - Playwright MCP: every click passes through the model, which is the cost this decision removes, and it leaves no test;
  - running on every pull request: minutes per run, and a browser is the least stable part of CI;
  - pixel comparison: fonts and browser versions differ between machines, so it fails without a fault;
  - bUnit: a second UI test library; logic is already tested in plain classes, and what is left needs a real browser;
  - automated accessibility checks for now: axe-core is MPL-2.0, outside the allowed licences. Step 33 has a manual check instead.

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
| 11 | B19: "the overview gives figures, not percentages"; the allocation chart needs shares. | Shares are report figures in `Reports` (a decimal fraction, step 23); the overview is unchanged. |
| 12 | 13: every report exports to CSV; DESIGN 9: nothing is computed in the Web app. | C18: CSV renders the DTO's figures, no arithmetic. |
| 13 | 2.4: scheduled `mongodump` plus a JSON or CSV export from the app. | C17: backup script and CSV now; JSON export in phase 6. |
| 14 | 4.1: `Priority` "added in the phase that uses it"; 4.6: a goal is "limit + target date" with no shape. | C14 and C16: both optional bucket fields (`MapOptional`, no upcaster). |
| 15 | Rule 5 and invariant 3: entries are never modified or deleted; C23 deletes `BalanceObserved` entries and their reversals from `budget_journal`. | C23: an explicit one-time exception, justified like 2.2's engine migration. Entries move verbatim to the ledger that owns them, with a backup first and a proof by replay. 2.3, 4.2 and section 7 name it; `docs/DECISIONS.md` records it. |
| 16 | Section 9: "bank import" and "day-to-day expense tracking" are out of scope. | C21: both become `[Later]` in the money ledger (balances first, then transactions); C26: phase 5a. Section 9 and 8 updated. |
| 17 | 2.6: V1 changes are additive only; after C22 Budget's journal never returns `BalanceObserved` or an `accountId`. | C22: both stay in Budget's V1, documented as no longer returned (`AccountId` until C25 stage 3, with the same meaning). Nothing is removed before a `V2`. |
| 18 | 2.1, 2.2 and 4.8: accounts belong to Budget (`budget_accounts`, `BalanceObserved` in the 4.2 table). | C22: a new Accounts context (new section 14, so sections 1 to 13 keep their numbers); 2.1, 2.2, 4.2 and 4.8 point to it. |
| 19 | C4: "comparing per account" was rejected because buckets are not per account. | C24: groups of linked accounts, still not amounts per account (C25). The per-currency check stays as the total. |
| 20 | 4.8 and C4: a reconciliation difference is an error to resolve; a spending account always differs from its buckets. | C24: purpose `Spending`. Its surplus is `unbudgeted`, not a difference, and its shortfall against its buckets still is one. |
| 21 | 5.1: `Location` = an `Account` with kinds that Budget's 4.8 would add in phase 3. | C22: `Location` refers to Accounts through `Accounts.Contracts`; the asset-holding kinds join Accounts in phase 3. |
| 22 | 2.1: a context reads another context's data only through `Contracts`; owner settings live in Budget (section 3). | C22: Accounts sends `GetOwnerSettings` (`Budget.Contracts`), and Budget's reconciliation sends `GetAccountBalancesOn` (`Accounts.Contracts`). No project cycle: each Application references only the other's Contracts. |
| 23 | Rule 4 and the architecture guard: only Infrastructure projects reference `MongoDB.Driver`; the migration tool needs it and both contexts' Infrastructure. | C23: a new guard role `Tool` (`src/Tools/`) that may do so, and that nothing references. ARCHITECTURE 2.2 and CONVENTIONS name it. |
| 24 | Rule 9, 2.3 ("two exceptions to owner scoping") and invariant 12: every query and write is filtered by `OwnerId`; rule 7: one transaction writes "the changed mutable documents of that context". The migration lists owners across all owners, reads and deletes raw BSON outside the typed collections, and commits one transaction across Budget's and Accounts' collections and heads. | C23: part of the recorded exception. It lists owner IDs across owners, then reads and writes everything per owner under that owner's ID, in one per-owner transaction spanning both contexts. ARCHITECTURE 2.2, 2.3 (a third exception) and invariant 12 name it; `docs/DECISIONS.md` records it. |
| 25 | Section 3 and C5: a stored past set is never changed, the format of `ref_fx_rates` does not change, and an answer without a registered currency is refused whole; 2.2 lists the ways reference data is written. A currency registered later would then never have past rates where sets are stored. | C28: a stored rate is final, not the set; an optional `notPublished`; an absent currency is a gap for that currency only. Sections 2.2 and 3 updated in step 31b. |
| 26 | Section 3: the reporting currency is one of PLN, EUR and USD; the plan's assumption "currencies stay PLN, EUR and USD". | C28: any registered currency, as the Api already accepts. Section 3 updated in step 31b. |
| 27 | C20: no new package in phase 2; an end-to-end suite needs a browser library. | C29: one test-only package, decided on its own; C20 still holds for the app. |
| 28 | 2.7: "all tests run on every push"; the end-to-end suite runs weekly and on demand. | C29: it is explicit, as the live-rate and timing tests already are. 2.7 worded in step 32b. |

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
| dotnet-stryker (tool) | 5.1.0 | 5.2.0 | Apache-2.0 | stays; an upgrade may be considered in step 32 |

**No new package is proposed** (6 Dec 2026; C29 adds one for tests, below).

**C21 to C27 (13 Dec 2026): no new package.** The new projects need your approval (CLAUDE.md: "no new project without asking"):
- `src/Accounts/FinTrack.Accounts.Domain`, `.Application`, `.Contracts`, `.Infrastructure` (C22), with the packages of the Budget projects of the same role;
- `tests/FinTrack.Accounts.Domain.Tests`, `FinTrack.Accounts.Application.Tests`, `FinTrack.Accounts.Infrastructure.IntegrationTests`. The Api tests stay in `FinTrack.Api.IntegrationTests`, folder `Accounts/`;
- `src/Tools/FinTrack.Tools.Migrate` (console, C23): `MongoDB.Driver` and `Microsoft.Extensions.*`, both already in use. It has no command-line package; it reads its arguments by hand;
- `tests/FinTrack.Tools.IntegrationTests`.

**C29 (25 Dec 2026): one new package and one new project, approved 25 Dec 2026:**

| Package | Version | Licence | Note |
|---|---|---|---|
| Microsoft.Playwright | 1.66.1 | MIT | only in `tests/FinTrack.E2E.Tests` (new project) |
| Microsoft.Playwright.Xunit.v3 | 1.66.1 | MIT | not used: C29, option (b) |

`MongoDB.Driver` joins the new project too; it is already in use.
