# FinTrack Stage 2c (before phase 3): implementation plan

## Context

Phase 2 is complete (step 33: PR #152): two linked ledgers, reports, goals, automatic allocation, 15 currencies and an end-to-end suite; 5421 tests. Before phase 3 the developer settled the open questions about the workflow, the architecture and the main functionality, and recorded them on 31 Dec 2026 in [before-phase-3.md](before-phase-3.md). This stage builds them.

Its largest part is a redesign of the budget core: every entry that moves money names an account, and a bucket can hold several currencies. There is no real data yet, so old entries need no transition.

Status: approved by the developer on 1 Jan 2027, who also answered its questions; the answers are worked in. A step's status in the Steps table is `todo`, `blocked` (the reason is in its file) or `done` (set in the step's own commit).

## Stage 2c scope

- **In:**
  - workflow and CI: agents, faster checks, costs recorded by a hook, the end-to-end suite on every pull request, a weekly restore of a backup;
  - small fixes: the settings fields, where forms return to, messages, chart labels, focus;
  - one shared write path for all journals;
  - the redesign: accounts on every entry, amounts per bucket, account and currency, moves and exchanges, payments that count in another currency, limits over several currencies, reversing a whole group, reconciliation per account, a guided first setup.
- **Only recorded (step 1), built later:** the points for phases 3, 4 and 5 and between 5 and 6 (E26).
- **Not in this stage:** see "Deliberately deferred".

## Decisions (E1 to E28)

Full text, with options and reasons, in [stage-2c/decisions.md](stage-2c/decisions.md), with the contradictions found and the package check. Most of it was decided by the developer; what this plan settles is marked there.

- **E1.** [Order: workflow, small fixes, write path, redesign; widen, move, narrow.](stage-2c/decisions.md#e1)
- **E2.** [Contracts V1 and stored shapes change in place, once. (changes the spec)](stage-2c/decisions.md#e2)
- **E3.** [No transition; the developer clears the database twice; the C23 tool goes in step 10b. (changes the spec)](stage-2c/decisions.md#e3)
- **E4.** [The model: an amount per bucket and account; the invariants. (changes the spec)](stage-2c/decisions.md#e4)
- **E5.** [Entry types and their fields; the new `Move`. (changes the spec)](stage-2c/decisions.md#e5)
- **E6.** [How Budget knows accounts; an account archived at the same moment is shown, not prevented. (changes the spec)](stage-2c/decisions.md#e6)
- **E7.** [Several currencies, a display currency, one `Unallocated`. (changes the spec)](stage-2c/decisions.md#e7)
- **E8.** [Conversions: suggested rate, typing, rounding.](stage-2c/decisions.md#e8)
- **E9.** [A plan paid in another currency: the credit is saved. (changes the spec)](stage-2c/decisions.md#e9)
- **E10.** [Loans across currencies. (changes the spec)](stage-2c/decisions.md#e10)
- **E11.** [Limits: today's rates for the current and future months, the official rate of its last day for a finished one; a missing rate may be typed, else the last known one counts. (changes the spec)](stage-2c/decisions.md#e11)
- **E12.** [Converted figures and goals at today's rates; zero needs no rate. (changes the spec)](stage-2c/decisions.md#e12)
- **E13.** [Allocation across currencies. (changes the spec)](stage-2c/decisions.md#e13)
- **E14.** [Reversals name what blocks them; a whole group in one action. (changes the spec)](stage-2c/decisions.md#e14)
- **E15.** [Reconciliation per account; home accounts go. (changes the spec)](stage-2c/decisions.md#e15)
- **E16.** [Investment buckets name accounts and join reconciliation. (changes the spec)](stage-2c/decisions.md#e16)
- **E17.** [Reports: exchanges, fees and the effect of rates apart. (changes the spec)](stage-2c/decisions.md#e17)
- **E18.** [Screens and the first setup. (changes DESIGN)](stage-2c/decisions.md#e18)
- **E19.** [One shared write path in the kernel. (changes the spec)](stage-2c/decisions.md#e19)
- **E20.** [Forms return to where they were opened; messages. (changes DESIGN)](stage-2c/decisions.md#e20)
- **E21.** [The time zone and number format fields.](stage-2c/decisions.md#e21)
- **E22.** [The plan-step workflow.](stage-2c/decisions.md#e22)
- **E23.** [The agents; `test-writer` becomes `tester` in step 2.](stage-2c/decisions.md#e23)
- **E24.** [`verify.ps1` and the cost record.](stage-2c/decisions.md#e24)
- **E25.** [CI.](stage-2c/decisions.md#e25)
- **E26.** [Recorded for later phases.](stage-2c/decisions.md#e26)
- **E27.** [What stage 2 left open.](stage-2c/decisions.md#e27)
- **E28.** [No new package.](stage-2c/decisions.md#e28)

## Assumptions

- The developer enters no real data before step 33 is merged, and clears `fintrack` after steps 20 and 24. Nobody else touches it.
- An account's currency never changes (so it is in the code today: no command changes it).
- Reports stay "as known today" (C6), and replay stays the only source of state (rule 6).
- A stored rate is final (step 31b of stage 2); so a finished month changes only when a missing official rate arrives ([E11](stage-2c/decisions.md#e11)).
- The cause of the settings fault (E21) is read from the code and MudBlazor's documentation, not reproduced; step 7 proves it first.
- Seven required checks on `main` are taken from the record; the workflow files alone do not show it.

## API surface (target)

| Function | Route | Notes |
|---|---|---|
| `AddDeposit`, `AddSpend`, `AddOpeningBalance`, `AddAdjustment`, `AddTransfer`, `AddBorrow`, `AddRepayment` (changed) | as in phases 1a and 1b | accounts (11, 12; required in 20); `planAmount`, `paidAmount`, `principal` (26); `typedRates` (27b) |
| `AddMove` | `POST /v1/journal/moves` | step 12 |
| `ReverseGroup` | `POST /v1/journal/groups/{groupId}/reversal` | step 14 |
| `GetJournal` (changed) | as before | the filter `accountId` (15) |
| `GetAccountDirectory` | none: a contract query of Accounts | step 11 |
| `GetAccountHoldings` | `GET /v1/accounts/holdings`, served by Budget | steps 13 and 15 |
| `GetReconciliation` (changed) | as before | a row per account (18); groups go (20) |
| `SetBucketHomeAccounts` | removed | step 20 |
| `SetBucketDisplayCurrency` | `POST /v1/buckets/{id}/display-currency` | step 24; on the screens 24b |
| `GetConversionRate` | `GET /v1/rates?from=&to=&on=` | step 22 |
| `GetBudgetOverview`, `GetBuckets` (changed) | as before | `places`, `lastAccountId` (15); `amounts`, `dues`, `total` (21); the old single figures go (24) |
| `CreatePlan`, `SetBucketLimit` (changed) | as before | `typedRates` (27b) |
| `GetEntryRates` | `GET /v1/rates/for-entry?on=&movement=<kind>:<bucketId>:<currency>`, `movement` repeated | step 27b |
| `GetPlans` and a plan's periods (changed) | as before | the date of today's rate; per finished month its rate, date and `preliminary` (27b) |
| Report queries (changed) | as before | step 22; plan versus actual also 26 |
| `PreviewAllocation`, `AllocatePayment` (changed) | as before | the account (12); `typedRates`, and `limitRates` on the preview (27b); `rates`, `credit`, `skipped`, and `occurredOn` on the preview (28) |

New error codes, each with a resource text and a `KnownCodes` entry:

| Code | Kind | Step |
|---|---|---|
| `account.holds_bucket_money` | 422 | 13 |
| `move.same_account`, `move.fee_exceeds_amount`, `move.amounts_inconsistent` | 400 | 12 |
| `borrow.fee_exceeds_amount`, `borrow.amounts_inconsistent`, `repayment.fee_exceeds_amount`, `repayment.amounts_inconsistent` | 400 | 12 |
| `entry.group_changed` | 409 | 14 |
| `plan.currency_mismatch`, `loan.currency_mismatch` | 422 | 24 |
| `plan.amount_required`, `plan.amount_not_allowed` | 422 | 26 |
| `limit.rate_needed` | 422 | 27b |

Changed: `bucket.insufficient_funds` gains `accountId` (11) and, on a reversal, `entryId` and `entryType` (14). `fx.rate_unavailable` stays a reason in answers and never refuses a write. Removed: `bucket.home_accounts_not_allowed`, `reconciliation.no_accounts` (20). `bucket.currency_mismatch` is no longer used once step 28 is done. Parameters are dates, months, IDs, type names and currency codes, never amounts.

## Rules for every step

- Branch `stage-2c/NN-short-name` from an up-to-date `main`; one conventional commit per step, after the one that records the previous step.
- Show the step's plan in a few lines, then do it. Wait for the developer only for what `orchestrator.md` lists.
- **Before code, `plan-reviewer` checks every C step once** (from step 2 on).
- **The database `fintrack` is never touched.** Steps 20 and 24 make its old content unreadable; only the developer clears it. Until step 33 it holds no real data.
- Tests first: domain test, domain code, handler, function, UI.
  - Property tests for every new invariant or calculation.
  - A new or changed Budget command joins `BudgetModelTests` and its coverage check (accepted and refused somewhere), a new Accounts command `AccountsModelTests`. The model's own arithmetic stays independent of the code it checks.
  - A new entry type follows `.claude/rules/entry-types.md` (from step 2; before that, `ledger.md`).
  - Every new stored shape gets a raw-BSON test. **Only steps 20 and 24 may break an old shape** (E2); in every other step what the step before stored still reads.
  - Web logic in plain classes with tests in `FinTrack.Web.Tests`.
- Every step that touches money tests: JPY, a date in the past, an archived account and bucket, a repeated command, a reversal, and a missing rate where a rate is used.
- A step leaves the app usable: the back end stays compatible with the screens of the step before, and the end-to-end suite is green on the pull request. What one form writes, every other form can use after the same merge. A step that changes a text, a role or a flow changes the suite too.
- 3 to 5 hand mutations with `scripts/dev/mutate.mjs`; report equivalent mutants honestly.
- `pwsh scripts/dev/verify.ps1` for builds (0 warnings), tests, hygiene and Sonar; the model test once with `CsCheck_Time=20` in a step that changes Budget.
- End to end on `fintrack_e2e_<step>` (skill `e2e-run`), never on another database. UI at 360 and 1280 px, light and dark.
- Plan files are ASCII only; edited files have LF endings.
- Write the "Result" note in the step file and set its status in the Steps table. Update ARCHITECTURE (with a row in `docs/DECISIONS.md`), CLAUDE.md, CONVENTIONS, `.claude/rules/` and DESIGN when a decision changes, and replace the "planned in plan 2c" text of a section when it is built.
- Commit, push and open the pull request once both gates pass, then wait for green CI. The developer reviews and merges. Stop after each step. **After step 20 the stage stops:** step 21 starts only after the developer has used the app and decided to go on (E1).
- After each step `code-reviewer`; CHANGES REQUIRED goes back to the same agent, the second time to a fresh one on Opus; then `planner` (rescope), and the developer decides.

## Steps

Complexity: **C** complex, **M** moderate, **R** routine. Each step is one file in [stage-2c/](stage-2c/), named like its branch. An agent gets the step file and the decisions it names, never this whole plan. The agent `test-writer` is called `tester` from step 2 on, which also changes the rows below.

| # | Step | Cx | Agent | Depends on | Status |
|---|---|---|---|---|---|
| | **Workflow and CI** | | | | |
| 1 | [Record the decisions](stage-2c/01-record-decisions.md) | R | orchestrator | approval | done |
| 2 | [Agents, shared checklist and the plan-step workflow](stage-2c/02-agents-and-workflow.md) | M | `backend-implementer`; guidance files by the orchestrator | 1 | todo |
| 3 | [A faster `verify.ps1` and hook self-test](stage-2c/03-verify-speed.md) | M | `backend-implementer` | 2 | todo |
| 4 | [Costs recorded by the hook](stage-2c/04-cost-record.md) | M | `backend-implementer` | 2 | todo |
| 5 | [CI: repository checks and end-to-end tests on every pull request](stage-2c/05-ci-pull-request.md) | M | `backend-implementer`; GitHub settings by the developer | 3 | todo |
| 6 | [Weekly: restore a backup, longer random histories](stage-2c/06-ci-weekly.md) | M | `backend-implementer` | 5 | todo |
| | **Small fixes** | | | | |
| 7 | [Time zone and number format offer every option](stage-2c/07-settings-fields.md) | R | `frontend-implementer` | 5 | todo |
| 8 | [Forms return to where they were opened; messages close](stage-2c/08-form-return.md) | M | `frontend-implementer` | 7 | todo |
| 9 | [Chart labels, donut tooltip and focus](stage-2c/09-charts-and-focus.md) | M | `frontend-implementer` | 8 | todo |
| | **Shared write path** | | | | |
| 10 | [One shared write path for journals](stage-2c/10-shared-write-path.md) | C | `ledger` on Opus | 6 | todo |
| 10b | [Remove the C23 migration tool](stage-2c/10b-remove-migration-tool.md) | R | `backend-implementer` | 10 | todo |
| | **Redesign 1: accounts on every entry** | | | | |
| 11 | [Accounts on entries, back end: single entries and transfers](stage-2c/11-accounts-on-entries.md) | C | `ledger` on Opus | 10b | todo |
| 12 | [Move between accounts; accounts on loans and allocation](stage-2c/12-move-loans-allocation-accounts.md) | C | `ledger` on Opus | 11 | todo |
| 13 | [Archiving asks the buckets; the race is shown](stage-2c/13-archive-and-holdings.md) | C | `ledger` on Opus | 12 | todo |
| 14 | [Reversals: name what blocks them; reverse a whole group](stage-2c/14-reversals.md) | C | `ledger` on Opus | 12 | todo |
| 15 | [Reads with accounts](stage-2c/15-reads-with-accounts.md) | M | `backend-implementer` | 13, 14 | todo |
| 16 | [Web: split the two large forms; shared account parts](stage-2c/16-web-split-forms.md) | M | `frontend-implementer` | 9, 15 | todo |
| 17 | [Web: accounts in every form that moves money](stage-2c/17-web-accounts-in-forms.md) | C | `frontend-implementer` | 16 | todo |
| 17b | [Web: Journal by account; reverse a whole allocation](stage-2c/17b-web-journal-reversal.md) | M | `frontend-implementer` | 17 | todo |
| 18 | [Reconciliation per account, back end](stage-2c/18-reconciliation-accounts.md) | M | `backend-implementer` | 15 | todo |
| 19 | [Web: Reconcile per account, Accounts tab, first setup](stage-2c/19-web-reconcile-accounts.md) | C | `frontend-implementer` | 17b, 18 | todo |
| 19b | [Tests and seeds name accounts](stage-2c/19b-tests-name-accounts.md) | M | `test-writer` | 19 | todo |
| 20 | [Accounts are required; the old model goes; **the database is cleared**](stage-2c/20-accounts-required.md) | C | `ledger` on Opus, then `frontend-implementer` | 19b | todo |
| | **Redesign 2: several currencies in a bucket** (**stop: the developer decides after step 20 whether it starts**) | | | | |
| 21 | [State and overview per currency](stage-2c/21-currencies-state-overview.md) | C | `ledger` on Opus | 20 | todo |
| 22 | [Reports per currency; the rate for a conversion](stage-2c/22-currencies-reports.md) | C | `backend-implementer` on Opus | 21 | todo |
| 23 | [Web: screens show several currencies](stage-2c/23-web-several-currencies.md) | C | `frontend-implementer` | 22 | todo |
| 24 | [A bucket holds several currencies; one `Unallocated`; **the database is cleared**](stage-2c/24-several-currencies-on.md) | C | `ledger` on Opus, then `frontend-implementer` | 23 | todo |
| 24b | [Web: choose the currency of entries, plans and limits; the display currency](stage-2c/24b-web-choose-currency.md) | C | `frontend-implementer` | 24 | todo |
| 25 | [Web: exchanges inside and between buckets](stage-2c/25-web-conversions.md) | C | `frontend-implementer` | 24b | todo |
| 26 | [Plans and loans paid in another currency, back end](stage-2c/26-plan-loan-credits.md) | C | `ledger` on Opus | 24b | todo |
| 27 | [Limits over several currencies, Domain: every month judged with the rate of its day](stage-2c/27-limits-month-rates.md) | C | `ledger` on Opus | 26 | todo |
| 27b | [Limits over several currencies, back end: rates loaded, a missing one asked for](stage-2c/27b-limits-several-currencies-on.md) | C | `ledger` on Opus | 22, 27 | todo |
| 28 | [Allocation across currencies, back end](stage-2c/28-allocation-currencies.md) | C | `ledger` on Opus | 27b | todo |
| 29 | [Web: pay a plan or a loan in another currency; limits](stage-2c/29-web-plan-loan-payments.md) | C | `frontend-implementer` | 25, 27b | todo |
| 30 | [Web: allocation across currencies](stage-2c/30-web-allocation-currencies.md) | C | `frontend-implementer` | 28, 29 | todo |
| | **Closing** | | | | |
| 31 | [End-to-end suite: the new scenario, and tests that can fail](stage-2c/31-e2e-scenario.md) | C | `test-writer` | 30 | todo |
| 32 | [Mutation testing and replay timing](stage-2c/32-mutation-testing.md) | M | orchestrator (Stryker runs), `test-writer` | 31 | todo |
| 33 | [Verification and docs sync](stage-2c/33-verification.md) | M | orchestrator; `test-writer` (exploratory session) | all | todo |

## Stage 2c is complete when...

- [ ] The agents have their right names and content, a check before a push does nothing twice, and a stage's cost comes from one command (E22 to E24).
- [ ] Every pull request runs the end-to-end suite and the hygiene check; a backup is restored and compared every week (E25).
- [ ] Both settings fields offer every option; forms return to where they were opened; every message closes by itself (E20, E21).
- [ ] The order of a journal write exists once (E19).
- [ ] No entry that moves money can be written or read without its account; no place of a savings bucket goes below zero at any point of the replay (E4, E5).
- [ ] An account with bucket money cannot be archived, and a crossed write is shown and can be repaired (E6).
- [ ] A bucket holds several currencies; changing its display currency changes no entry, plan or limit (E7).
- [ ] Money can be exchanged wherever it moves, with the amounts that the owner confirmed (E8).
- [ ] A plan and a loan can be paid in another currency, and a later rate changes no credit; a plan asks again when a rate falls, and a finished month stays as on its last day; balances, loans and credits are the same whatever the rates are (E9 to E11).
- [ ] An allocation across currencies sums exactly to the payment, overpays no loan, and can be reversed as a whole (E13, E14).
- [ ] Reconciliation compares each account; an adjustment settles its difference (E15, E16).
- [ ] Reports show exchanges, fees and the effect of rates apart from payments, in tables and CSV (E17).
- [ ] The first setup leads from an empty database to the first entry (E18).
- [ ] The scenario passes on the published apps in CI, and each behaviour test is known to be able to fail (step 31).
- [ ] Mutation testing and replay timing are recorded (step 32).
- [ ] The documents and the agents describe what was built; the exception of E2 is closed (step 33).

## Deliberately deferred

- **Phase 3:** linked ledgers that disagree, a type for asset quantities, accounts that hold assets, time-weighted return, XIRR and drawdown, whether a message centre makes sense.
- **End of phase 4:** benchmark, risk and concentration, rebalancing hints.
- **Phase 5:** imported balances compared with the places; account transactions and spending categories; replay measured again.
- **Between 5 and 6:** closed months, reports as known on a date, the tax report.
- **Later:** loan interest; account balances below zero; notifications; a remainder rule per bucket; a date format apart from the number format; translations; automated accessibility checks and pixel comparison.
- **Phase 6:** the full JSON export; deployment, signed builds and a component list; whether to serve other users is decided after it.
- **Not built, with its reason:** paying more than 50 open loans of one lender at once (E13); an own agent for Investments (the phase 3 plan decides).

## Verification of the whole stage

A clean clone, the build, the tests, then the rows of [stage-2c/scenario.md](stage-2c/scenario.md) through the suite, and [step 33](stage-2c/33-verification.md).
