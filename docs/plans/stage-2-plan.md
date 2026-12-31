# FinTrack Phase 2 (Budget extensions): implementation plan

## Context

Phase 1b is complete and merged (step 20: PR #64, `c685928`): plans with carry-over, pauses, limits, loans without interest, `Adjustment`, manual allocation, the overview extras and "needs attention". 3090 tests, 3 explicit and skipped; CI green on the pull request and on `main`. Step 19 measured replay: 23 ms for the overview and 32 ms for one command on five years of history (1,796 entries), 70 ms and 79 ms on 6,156 entries. No stored projection is needed (decision log).

Phase 2 extends the Budget (ARCHITECTURE 8). The owner compares the app with a spreadsheet every month, so the plan delivers **reconciliation** and the **monthly report** first. Every step keeps the stored format readable: new fields are optional (`MapOptional`), new entry types and collections are additions, and nothing stored by 1a or 1b changes.

Status: approved 6 Dec 2026 by the developer, with every decision as written (C1 to C20), including the spec and DESIGN changes they mark and the new error codes. Revised and approved 13 Dec 2026 with C21 to C27 (the Accounts context; C26 decided: phase 5a). No new package, except the test-only one of C29. A step's status in the Steps table is `todo`, `blocked` (the reason is in its file) or `done` (set in the step's own commit, so it counts once that is merged).

**Revision of 13 Dec 2026 (approved 13 Dec 2026).** After stage 2a, Accounts become their own context before stage 2b continues (C21 to C27). Budget stays the allocation ledger (what money is for). Accounts becomes the money ledger (where money is): accounts and balances now, account transactions later. New steps 15 to 22 are inserted, and the former steps 15 to 25 become 23 to 33. Notes written in steps 1 to 14 use the old numbers.

**Revision of 25 Dec 2026 (approved 25 Dec 2026).** Step 31b and C28 add 12 currencies and make a missing rate concern one currency only. No other step is renumbered; step 32 now depends on 31b.

**Second revision of 25 Dec 2026 (approved 25 Dec 2026).** Steps 32b to 32d and C29 add an end-to-end regression suite in C# with the Playwright library: weekly in CI, on demand and at the end of a stage, never a required check. Step 33 runs it in place of clicking the scenario by hand, and gains an exploratory session, an upgrade rehearsal and a short manual check. No other step is renumbered.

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
- **In, Accounts context (before 2b, C21 to C27):**
  - the Accounts context with its own collections; Budget reads balances through `Accounts.Contracts`;
  - the one-time migration out of Budget, proven by replay;
  - each account's balance history on the Accounts tab;
  - home accounts, account purpose, and reconciliation by groups of linked accounts.
- **In, stage 2b (charts, goals, automatic allocation):**
  - net worth over time, bucket history, plan versus actual and allocation share, each as a chart with a table and CSV;
  - category colours;
  - goals with a date;
  - `Priority` and `RemainderPolicy`, with automatic and semi-automatic allocation;
  - database-side journal paging with a server-side type filter;
  - a marker on a plan version superseded in the same month;
  - 12 more currencies, 15 in total (C28);
  - mutation testing and replay timing;
  - an end-to-end regression suite (C29), then verification.
- **Not in phase 2:**
  - stored projections and period snapshots (C9; rule 6: the step-19 figures need neither);
  - per-bucket `RemainderPolicy` (C14);
  - an account on Budget entries, and amounts per bucket and account (C3, C25);
  - the money ledger: account transactions, own-account transfers, categories (C21; phase 5a, C26);
  - negative account balances (C2);
  - the full JSON export (C17);
  - Playwright MCP, pixel comparison, bUnit, automated accessibility checks, and the end-to-end suite as a required check (C29).
- **Later (unchanged):** loan interest, cross-currency loans, reversing a whole group in one action, notifications.
- **Other phases:** Investments (accounts that hold assets, market value, portfolio charts), Integrations (imported balances as drafts), Cloud, and any AI or LLM code.

## Decisions (C1 to C29)

Full text, with options and reasons, in [stage-2/decisions.md](stage-2/decisions.md) (with the contradictions found and the package check). Summary:

- **C1.** [Size and order: two stages in one plan, with a checkpoint.](stage-2/decisions.md#c1)
- **C2.** [Accounts: a mutable document; balances are journal entries. (changes the spec)](stage-2/decisions.md#c2)
- **C3.** [Entries do not name an account.](stage-2/decisions.md#c3)
- **C4.** [Reconciliation. (changes the spec)](stage-2/decisions.md#c4)
- **C5.** [Historical FX rates. (changes the spec)](stage-2/decisions.md#c5)
- **C6.** [Reports by replay: month-end checkpoints in the one state builder.](stage-2/decisions.md#c6)
- **C7.** [The monthly report.](stage-2/decisions.md#c7)
- **C8.** [Charts: MudBlazor 9.13, no new package. (changes DESIGN)](stage-2/decisions.md#c8)
- **C9.** [Period snapshots: not built; recorded as defined. (changes the spec)](stage-2/decisions.md#c9)
- **C10.** [Navigation: Reports, and a "More" item on phones. (changes DESIGN)](stage-2/decisions.md#c10)
- **C11.** [Category colours. (changes DESIGN)](stage-2/decisions.md#c11)
- **C12.** [Bulk pause and resume: one group, no `BatchId`. (changes the spec)](stage-2/decisions.md#c12)
- **C13.** [Proportional repayment: an allocation line, not a new command.](stage-2/decisions.md#c13)
- **C14.** [`Priority` and `RemainderPolicy`. (changes the spec)](stage-2/decisions.md#c14)
- **C15.** [Automatic and semi-automatic allocation: the engine still writes nothing.](stage-2/decisions.md#c15)
- **C16.** [Goal with a date: a bucket field and a computed forecast. (changes the spec)](stage-2/decisions.md#c16)
- **C17.** [Backups and export.](stage-2/decisions.md#c17)
- **C18.** [CSV format.](stage-2/decisions.md#c18)
- **C19.** [Database-side journal paging and a type filter.](stage-2/decisions.md#c19)
- **C20.** [No new package.](stage-2/decisions.md#c20) (C29 is the one exception, for tests)
- **C21.** [Two linked ledgers: Budget says what money is for, Accounts says where it is. (changes the spec)](stage-2/decisions.md#c21)
- **C22.** [An Accounts context now, before stage 2b. (changes the spec)](stage-2/decisions.md#c22)
- **C23.** [A one-time migration out of Budget: a recorded exception to rule 5. (changes the spec)](stage-2/decisions.md#c23)
- **C24.** [Home accounts, groups of linked accounts, and an account purpose. (changes the spec)](stage-2/decisions.md#c24)
- **C25.** [Exact amounts per bucket and account: derived later, in three stages. (changes the spec)](stage-2/decisions.md#c25)
- **C26.** [When the money ledger comes: phase 5a, after Investments.](stage-2/decisions.md#c26)
- **C27.** [Extension points recorded, not built.](stage-2/decisions.md#c27)
- **C28.** [More currencies; a missing rate concerns one currency only. (changes the spec)](stage-2/decisions.md#c28)
- **C29.** [An end-to-end suite with the Playwright library, one new test-only package. (changes the spec)](stage-2/decisions.md#c29)

## Assumptions

- Currencies are the 15 of C28 since step 31b (before it PLN, EUR and USD); reconciliation and reports are per currency first, converted second (invariant 11).
- Reports are "as known today" (C6): a backdated entry changes past months' figures, and each report says so.
- A month end is the last day of the month in the owner's time zone; the current month's point is today.
- Frankfurter's time-series endpoint answers a range of business days with EUR as base; step 7 pins its shape with a recorded answer (tests never call the network).
- `Budget.Domain` stays pure; every new figure is a function of buckets, accounts, journal and today.
- Every new write is an `ILedgerCommand` (`JournalWriter` for entries, the ledger version for documents), answers 204 and joins `BudgetModelTests`.
- Every new error code gets a resource text and a `KnownCodes` entry in its step; parameters are dates, months, IDs, never amounts.
- Accounts follows Budget's patterns (ledger `accounts`, state builder, loader, `AccountsModelTests`). The contexts read each other only through contracts (C22).
- Only the developer runs the migration on `fintrack`, after a backup (C23).

## API surface (target)

| Function | Route | Notes |
|---|---|---|
| `CreateAccount`, `RenameAccount`, `ArchiveAccount`, `UnarchiveAccount` | `POST /v1/accounts`, `POST /v1/accounts/{id}/rename`, `/archive`, `/unarchive` | `id`, `name`, `currency`, `kind`; as buckets; `purpose?` (step 20). Every account route is served by Accounts from step 17, unchanged (C22) |
| `GetAccounts` | `GET /v1/accounts?includeArchived=` | each with its latest balance and date; `purpose` (step 20) |
| `RecordAccountBalances` | `POST /v1/accounts/balances` | `groupId?`, `occurredOn`, `lines [{ id, accountId, balance }]`, note |
| `ReverseBalanceObservation` (step 17) | `POST /v1/accounts/balances/reversals` | the body of `POST /v1/journal/reversals` (C22) |
| `GetAccountBalanceHistory` (step 17) | `GET /v1/accounts/{id}/balances` | observations newest first, each with its reversal (C22) |
| `GetAccountBalancesOn` (step 16) | none: a contract query | every account with its balance on `asOf`; sent by Budget's reconciliation (C22) |
| `SetAccountPurpose` (step 20) | `POST /v1/accounts/{id}/purpose` | `Savings` or `Spending` (C24) |
| `SetBucketHomeAccounts` (step 20) | `POST /v1/buckets/{id}/home-accounts` | `accountIds` (empty clears); `BucketDto.homeAccountIds` (C24) |
| `GetReconciliation` | `GET /v1/reconciliation?asOf=` | per currency: buckets total, accounts, difference or reason, proposed adjustment (C4); from step 21 `unbudgeted` and `groups` (C24) |
| `GetMonthlyReport` | `GET /v1/reports/monthly?month=` | C7 |
| `GetNetWorthHistory` | `GET /v1/reports/net-worth?from=&to=` | month-end points per currency and converted (C5, C6); `from` and `to` optional, resolved in the answer, at most 120 months |
| `GetBucketHistory` | `GET /v1/reports/buckets/{id}/history?from=&to=` | month-end balance and the month's movements; range as net worth |
| `GetPlanVersusActual` | `GET /v1/reports/plan-versus-actual?from=&to=&bucketId=` | accrued and contributed per month, per bucket and per currency in total; range as net worth |
| `GetAllocationShares` | `GET /v1/reports/allocation` | each active bucket converted at the current rate and its share today |
| `PausePlans`, `ChangePlanPauses` | `POST /v1/plans/pauses`, `POST /v1/plans/pauses/changes` | C12 |
| `SetBucketPriority`, `SetBucketGoal` | `POST /v1/buckets/{id}/priority`, `POST /v1/buckets/{id}/goal` | C14, C16 |
| `PreviewAllocation` (changed) | as in 1b | line kind `LoansOfBucket`: a fifth target `loansOfBucketId`, answered with a `loans` list (C13, step 12); `mode` (`Manual` default, `Automatic`) and the `ask` item (C15); `preselected`, in both modes (C14) |
| `SaveOwnerSettings` (changed) | `PUT /v1/settings` | optional `remainderPolicy`, default `Ask` |
| `GetJournal` (changed) | as in 1a | optional `types`; database-side paging (C19); no `BalanceObserved` from step 17 (C22) |
| `GetBudgetOverview`, `GetBuckets`, `GetPlan` (changed) | as before | `priority`, `goal` (`targetMonth`, `requiredMonthly`, `forecastMonth`); `PlanVersionDto.supersededInSameMonth` |

Every addition to V1 is additive: new properties go last, with a default or as `required` init properties (B18, step 13 convention). New enum members: `JournalEntryType.BalanceObserved` (a line kind is the target it sets, so `LoansOfBucket` is a new target, not an enum member; step 12). New enums: `AccountPurpose` (step 20). From step 17, Budget's V1 keeps `JournalEntryType.BalanceObserved` and `JournalEntryDto.AccountId` but never returns them (2.6: a removal is a `V2`; C22). The Accounts DTOs move to `FinTrack.Accounts.Contracts.V1` with identical JSON.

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
| `bucket.home_accounts_not_allowed` | 422 | (step 20: an investment bucket, C24) |

From step 17 the `account.*` codes belong to `AccountsErrorCodes`, with the same strings; the reused codes are listed in C22 and C24.

Reused: `plan.past_period_changed`, `plan.pause_overlaps`, `plan.not_found`, `plan.ended`, `plan.pause_not_found`, `plan.months_invalid` and `bucket.archived`, each with a `planId` parameter when one line of a bulk pause command causes it (step 10); `fx.rate_unavailable`, `bucket.insufficient_funds`, `entry.*`, `validation.failed`.

## Rules for every step

- Branch `stage-2/NN-short-name` from an up-to-date `main`; one conventional commit per step, after the one that records the previous step.
- Show the step's plan in a few lines, with a recommendation wherever there is a trade-off, then do it. Wait for the developer only when a decision changes stored data, a contract's meaning or a visible design rule, or adds a package.
- Tests first: domain test, domain code, handler, function, UI.
  - Property tests for every new invariant or calculation.
  - A new Budget command joins `BudgetModelTests` and its coverage check (accepted and rejected somewhere). A new Accounts command joins `AccountsModelTests` in the same way (from step 16).
  - A new entry type gets its stable name in `BudgetMongoMapping.JournalEntryTypes`, a case in `BudgetState.Apply`, `JournalEntryDependencies`, `ReverseEntry`'s list and the journal mapping and filter, and a raw-BSON test. In Accounts, the counterparts are `AccountsMongoMapping` and `AccountsState`.
  - Every new stored shape gets a raw-BSON test, and a test that 1a and 1b documents still read unchanged.
  - Web logic in plain classes with tests in `FinTrack.Web.Tests`.
- Then 3 to 5 hand mutations, each compiling and each caught; report equivalent mutants honestly. Afterwards `dotnet build --no-incremental`.
- Build Debug and Release with 0 warnings; `dotnet test` (Release, as CI runs it); the model test once with `CsCheck_Time=20` in a step that changes Budget.
- End to end with `pwsh scripts/run-local.ps1` against `Mongo__DatabaseName=fintrack_e2e_<step>`, offline rates where they do not matter (`FxRates__BaseAddress=http://127.0.0.1:9/`, `FxRates__Timeout=00:00:02`). Drop the database afterwards and never touch `fintrack`. Check ports 7071, 5180 and 10000 are free (Rider's Azurite on 10000 is reused, never stopped).
- UI at 360 and 1280 px, light and dark (`node .claude/skills/e2e-run/scripts/screenshot.mjs`).
- Edited files LF (`git ls-files --eol`), `git diff --check main` clean, no new characters above U+007F unless deliberate (compare with `git show main:<file>`).
- Write the "Result" note in the step file (what was verified and what was not) and set its status in the Steps table. Update ARCHITECTURE (with a row in `docs/DECISIONS.md`), CLAUDE.md, `docs/CONVENTIONS.md`, `.claude/rules/` and DESIGN when a decision changes.
- **Commit, push and open the PR once both gates pass** (from step 31b; `docs/plans/workflow-plan.md`, W-A), then wait for green CI. The developer reviews the PR and merges it with a merge commit. Then delete the branch on GitHub and locally, pull `main`, confirm CI on `main`. Stop after each step.
- After each step `code-reviewer`; CHANGES REQUIRED goes back to the same agent (`SendMessage`), the second time to a fresh one on Opus; then `planner` (rescope), and the developer decides.

## Steps

Complexity: **C** complex, **M** moderate, **R** routine.

Each step is one file in [stage-2/](stage-2/), named like its branch. An agent gets the step file and the decisions it names, never this whole plan.

| # | Step | Cx | Agent | Depends on | Status |
|---|---|---|---|---|---|
| | **Stage 2a: reconcile and report** | | | | |
| 1 | [Record the phase 2 decisions; fix the run script](stage-2/01-record-decisions.md) | R | orchestrator (script edit reviewed by `code-reviewer`) | approval | done |
| 2 | [Backup script](stage-2/02-backup-script.md) | R | `implementer` (the script, the module and the check line); the docs and the hand verification by the orchestrator | 1 | done |
| 3 | [Slice: accounts and recorded balances, back end](stage-2/03-accounts-backend.md) | C | `budget-ledger` | 1 | done |
| 4 | [Reconciliation query](stage-2/04-reconciliation.md) | M | `implementer` | 3 | done |
| 5 | [Web: Accounts and Reconcile](stage-2/05-accounts-reconcile-web.md) | C | `frontend-implementer` | 4 | done |
| 6 | [Month-end history in the state builder](stage-2/06-month-end-history.md) | M | `budget-ledger` | 1 | done |
| 7 | [Historical FX rates](stage-2/07-historical-fx-rates.md) | M | `senior-implementer` | 1 | done |
| 8 | [Monthly report, back end](stage-2/08-monthly-report.md) | M | `implementer` | 6, 7 | done |
| 9 | [Web: Reports page, monthly report, CSV, navigation](stage-2/09-reports-page.md) | C | `frontend-implementer` | 8 | done |
| 10 | [Slice: bulk pause and resume, back end](stage-2/10-bulk-pause.md) | M | `budget-ledger` | 1 | done |
| 11 | [Web: bulk pause and resume](stage-2/11-bulk-pause-web.md) | M | `frontend-implementer` | 10 | done |
| 12 | [Proportional repayment, back end](stage-2/12-proportional-repayment.md) | M | `budget-ledger` | 1 | done |
| 13 | [Web: proportional repayment](stage-2/13-proportional-repayment-web.md) | R | `frontend-implementer` | 12 | done |
| 14 | [Stage 2a verification and docs](stage-2/14-stage-2a-verification.md) | R | orchestrator | 2 to 13 | done |
| | **Accounts context (before stage 2b; C21 to C27)** | | | | |
| 15 | [Record the Accounts decisions](stage-2/15-record-accounts-decisions.md) | R | orchestrator | approval | done |
| 16 | [The Accounts context, built beside Budget](stage-2/16-accounts-context.md) | C | `ledger` (opus) | 15 | done |
| 17 | [Switch to the Accounts context; Budget without accounts](stage-2/17-accounts-switch.md) | C | `ledger` (opus) | 16 | done |
| 18 | [Migration of accounts and balances out of Budget](stage-2/18-accounts-migration.md) | C | `ledger` (opus); the run on `fintrack` by the developer | 17 | done |
| 19 | [Web: an account's balance history; the Journal without balances](stage-2/19-accounts-history-web.md) | M | `frontend-implementer` | 17 | done |
| 20 | [Home accounts and account purpose, back end](stage-2/20-home-accounts.md) | M | `ledger` | 18 | done |
| 21 | [Reconciliation by groups of linked accounts](stage-2/21-group-reconciliation.md) | C | `implementer` | 20 | done |
| 22 | [Web: home accounts, purpose and group reconciliation](stage-2/22-group-reconciliation-web.md) | C | `frontend-implementer` | 19, 21 | done |
| | **Stage 2b: charts, goals, automatic allocation** | | | | |
| 23 | [Report queries over time](stage-2/23-report-queries.md) | M | `implementer` | 22 | done |
| 24 | [Web: charts and category colours](stage-2/24-charts-web.md) | C | `frontend-implementer` | 23 | done |
| 25 | [Goals with a date, back end](stage-2/25-goals.md) | M | `ledger` | 22 | done |
| 26 | [Web: goals](stage-2/26-goals-web.md) | M | `frontend-implementer` | 25 | done |
| 27 | [`Priority` and `RemainderPolicy`, back end](stage-2/27-priority-remainder-policy.md) | M | `ledger` | 22 | done |
| 28 | [Automatic and semi-automatic allocation, back end](stage-2/28-automatic-allocation.md) | C | `ledger` | 12, 27 | done |
| 29 | [Web: priorities and automatic allocation](stage-2/29-automatic-allocation-web.md) | C | `frontend-implementer` | 28 | done |
| 30 | [Database-side journal paging and a type filter](stage-2/30-journal-paging.md) | M | `senior-implementer` | 22 | done |
| 31 | [Small Web items](stage-2/31-small-web-items.md) | R | `implementer` (DTO), then `frontend-implementer` | 30 | done |
| 31b | [More currencies](stage-2/31b-more-currencies.md) | C | `backend-implementer` on Opus (FX, kernel), then `frontend-implementer` | 31 | done |
| 32 | [Mutation testing and replay timing](stage-2/32-mutation-testing.md) | M | orchestrator (Stryker runs), `test-writer` | 31b | done |
| 32b | [End-to-end suite: harness and first test](stage-2/32b-e2e-harness.md) | C | `backend-implementer` on Opus | 31b, 32 | done |
| 32c | [End-to-end suite: the phase 2 scenario](stage-2/32c-e2e-scenario.md) | C | `test-writer` | 32b | done |
| 32d | [End-to-end suite: UI behaviour and the exploratory mode](stage-2/32d-e2e-behaviour.md) | M | `test-writer`; skills and docs by the orchestrator | 32b, 32c | done |
| 33 | [Phase 2 verification and docs sync](stage-2/33-phase-2-verification.md) | M | orchestrator; `test-writer` (exploratory session); `backend-implementer` (one script switch); the developer (upgrade rehearsal, manual check) | all | done |

## Phase 2 is complete when...

- [x] Accounts can be created, archived only when empty, and their balances recorded and reversed; reconciliation per currency gives the difference or why it is missing, and an adjustment resolves it after a summary (C2 to C4). *Evidence:* steps 3 to 5; suite rows.
- [x] Accounts live in their own context (`accounts_*`). Budget holds no account and no observation, and reads balances only through `Accounts.Contracts`. Each account's balance history is on the Accounts tab (C22). *Evidence:* steps 16, 17, 19.
- [x] The migration moved a 2a database once: the replay proof is equal, a second run writes nothing, and the developer's run on `fintrack` is recorded (C23). *Evidence:* step 18, with the developer's run of 20 Dec 2026.
- [x] Home accounts group buckets and accounts. Reconciliation compares each group and the rest, and shows a spending account's surplus as unbudgeted. Without home accounts and spending accounts the figures equal step 4's (C24). *Evidence:* steps 20 to 22.
- [x] The monthly report shows income (deposits only), opening balances, spends, transfers, adjustments apart, loans opened and repaid, plan shortfalls carried over and the change in net worth, per currency and converted with rate dates; CSV export works (C7, C18). *Evidence:* steps 8 and 9.
- [x] Historical rates are fetched once per range, stored by date and never invented: a missing one is a gap with its reason (C5). *Evidence:* step 7.
- [x] Bulk pause and resume write one group, all or nothing; invariant 6 holds (C12). *Evidence:* steps 10 and 11.
- [x] Proportional repayment sums exactly and never exceeds a loan (C13). *Evidence:* steps 12 and 13.
- [x] Net worth over time, plan versus actual, allocation and bucket history are charts with tables, gaps and category colours (C6, C8, C11). *Evidence:* steps 6, 23 and 24; step 33.
- [x] Goals show the required monthly amount and a forecast, never stored (C16). *Evidence:* steps 25 and 26.
- [x] Automatic and semi-automatic allocation propose by priority, ask on a tie, and write only what is confirmed; invariant 9 (C14, C15). *Evidence:* steps 27 to 29.
- [x] The Journal pages in the database with a type filter (C19). *Evidence:* step 30.
- [x] 15 currencies can be used for buckets, accounts and reporting, one of them (JPY) without decimals; past rates of a new currency are added to stored days without changing a stored value, and a currency without a rate leaves the others' rates intact (C28). *Evidence:* step 31b.
- [x] `BudgetModelTests` and `AccountsModelTests` cover every new command; every new stored shape has a raw-BSON test; 1a, 1b and (migrated) 2a documents read unchanged. *Evidence:* the rule of every step, in the steps' own Result notes; step 32.
- [x] Mutation testing and timing recorded; no projection unless the timing requires it. *Evidence:* step 32.
- [x] Release build 0 warnings; `dotnet test` green locally and in CI (MongoDB 8.0). *Evidence:* step 33: total 5421, failed 0, in both.
- [x] The end-to-end suite passes on the published, trimmed app, locally and in the weekly CI job: scenario rows 1 to 21, the offline check and the UI behaviour tests. It can only use a `fintrack_e2e_suite_*` database it created (C29). *Evidence:* steps 32b to 32d; step 33: 18 of 18 on a clean clone and in CI.
- [x] The exploratory session's and the manual check's findings are triaged, none that stops the phase is open, and the developer's upgrade rehearsal is recorded (step 33). *Evidence:* step 33: the rehearsal was skipped by the developer, and the parts of the manual check are not reported one by one.
- [x] ARCHITECTURE, CLAUDE.md, CONVENTIONS, DESIGN, README, LOCAL-SETUP and GETTING-STARTED describe what was built. *Evidence:* step 33.

## Deliberately deferred

- **Later:**
  - loan interest, cross-currency loans, reversing a whole group in one action, notifications;
  - a "closed month" (C9);
  - per-bucket `RemainderPolicy` (C14);
  - an optional `accountId` on Budget entries without a transaction, and the opening placement (C25 stage 3);
  - negative account balances;
  - automated accessibility checks and pixel comparison in the end-to-end suite (C29);
  - a date or number format chosen separately from the locale (today the locale decides both);
  - translations of the UI (ARCHITECTURE 2.7; the texts are already in resource files);
  - the extension points of C27: external account ID, a balance recorded only when it changes, auto-confirm of imported balances.
- **Phase 3:** asset-holding accounts and their kinds in the Accounts context, `Location` through `Accounts.Contracts`, home accounts of investment buckets, investment buckets in reconciliation, the dashed net-invested line.
- **The money ledger** (C21, C25 stage 2; phase 5a, after Investments, C26): account transactions by hand, own-account transfers naming a bucket, spending categories, the transaction-to-draft link.
- **Phase 5:** imported balances as drafts of `BalanceObserved` (Accounts); bank import (C21).
- **Phase 6:** the full JSON export with account deletion; whether one owner's data can be restored alone (a per-owner import), to be decided with it (step 2).
- **When measured:** stored projections and period snapshots (rule 6).

## Verification of the whole phase

Clean clone, build, test, then the scenario through the UI, the offline check and CI: [stage-2/scenario.md](stage-2/scenario.md). With C29 the suite does this (steps 32b to 32d); what stays by hand is in [step 33](stage-2/33-phase-2-verification.md).

## What comes next

Decided by the developer on 31 Dec 2026: before phase 3 there is a stage of its own. It settles the developer's questions about the main functionality, and improves the workflow.

1. **Discuss.** The developer brings the questions, and they are taken one by one. Each outcome is written into the list below: the question, what was decided, and what changes. No code.
2. **Plan.** When the list is complete, `planner` writes the stage's plan from it, `plan-reviewer` checks it, and the developer approves it.
3. **Build** step by step, as in phase 2.
4. Only then phase 3 (Investments: crypto) is planned.

Points for that stage:
- *From the developer:* none recorded yet.
- *Left open by step 33,* to be taken up or dropped there: the parts of the manual check that were not reported (a real phone, keyboard only, a screen reader, a CSV in Excel), and what its Result note lists as "known and left".
