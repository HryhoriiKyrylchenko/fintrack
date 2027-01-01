# The stage before phase 3: points

**Planned on 1 Jan 2027 as stage 2c:** [stage-2c-plan.md](stage-2c-plan.md), with its [decisions](stage-2c/decisions.md) E1 to E28. This file stays as the record of the discussion; where the two differ, the plan counts.

What the developer and Claude settle before this stage is planned: each question, what was decided and what changes. Nothing here is built before the stage's plan is approved. How the stage goes: [stage 2 plan, "What comes next"](stage-2-plan.md#what-comes-next).

Add a point under its heading; this file is enough to read for that.

## Workflow

From the developer, decided 31 Dec 2026. The figures price the logged sessions since 20 Dec 2026 at API list prices, about $380 in total. What slices and handovers saved is an estimate from the logs, not a side-by-side test.

1. **Do slices cost fewer tokens than one run?** Yes, but not by much: about $7 to $14 over the logged steps. The gain is large when both slices are long (step 17: about $4) and close to none when they are short (steps 21 and 22).
   - *Decided:* a C step keeps its slices. Small work is not split to save tokens.
   - *Changes:* the skill `run-plan-step`, phase 2, says so.
2. **Does the 150k context limit work?** Only as a late reminder: it is checked after phase 3, and most main sessions pass it long before (step 32c reached 248k without a handover). The handovers of steps 32b and 32d saved about $0.25 to $0.50 each. Five sessions that went on after a break of 2.5 to 10 hours wrote their whole context to the cache again, for about $7; fresh sessions would have cost about $2.50.
   - *Decided:* 150k stays as a guide. New rule: hand over before any break longer than an hour.
   - *Decided:* the Handover block is updated after every slice and every phase, not only after phase 3. A session that crashes, is compacted or stops early then leaves its decisions behind, not only a diff. The block holds a few lines: what is done, what was decided, what comes next. Each update replaces the last one, so it stays short. Expected cost: about $0.03 per update at 150k context.
   - *Changes:* `run-plan-step`: "Handover", which must also work in the middle of a phase, and phases 2 to 4, which update the block.
3. **Does the token check belong elsewhere in the workflow?** Yes. It costs only about $0.10 to $0.20 per step, but it adds work to every step and measures the wrong thing: cache writes are 46 % of the cost, cache reads 29 % and output 25 %, and `results.md` leaves the writes out.
   - *Decided:* the `SessionEnd` hook records the cost, cache writes included, without a model. A script's report is read once per stage. A plan step records only the previous step's merge note.
   - *Changes:* `token-usage.mjs`, `session-usage.mjs`, `step-context.mjs`, the skills `token-usage` and `run-plan-step` (phase 0), and the statement in `results.md` that cache reads dominate the cost.
4. **What fills the main session's context, and what can go?** Measured over the 11 main sessions of steps 31b to 33 (about $42 of those steps' $107); the shares are estimated from character counts. The start is about 31 % of the context's cost (45k tokens per session), source code and diffs about 18 % (31k), its own output about 18 %, agent reports and other messages about 11 %. There is no single large waste.
   - *Decided:* read less code. Before the first delegation the orchestrator only searches. Afterwards it reads only what touches money rules, stored formats or an agent's doubt; `code-reviewer` reads the rest. Halving this reading would save about $2.60 of the $107.
   - *Decided:* a smaller start. Skills and connectors that this project never uses are not loaded in its sessions. Each 10k tokens less saves about $2.00 of the $107. How much can go is not measured yet: measure the start before and after.
   - *Decided:* the main session stays on Opus for now. Sonnet would cost about 20 % less per step at the same number of turns, but this session settles the agents' doubts and decides what goes to the developer.
   - *Changes:* `orchestrator.md` ("What you do yourself", "Keep your context small"), `run-plan-step` (phases 1 and 2, which now say "Read the code yourself, fixes included"), and the settings that choose skills and connectors.
5. **Why are the build and the checks slow, and what can go?** The main cause was the developer's machine: on battery with the power mode "Best power efficiency". Plugged in with "Best performance", a full rebuild takes 54 s instead of about 118 s, the test suite 33 s instead of about 56 s, and the hook self-test 98 s instead of about 145 s. The analyzers cost only about 5 s of a full build. The test suite and CI (3 to 5 minutes) stay as they are.
   - *Decided:* `verify.ps1` runs the hook self-test only when something other than Markdown changed under `.claude/`, or a script that it tests. In steps 32 to 33 only Markdown had changed there, and the self-test still ran. This saves about 100 s per run in such a step. CI still runs it every time, and the check of the guidance files always runs.
   - *Decided:* `verify.ps1` has no Debug build of its own, because the Sonar check already builds everything in Debug. This saves perhaps 15 s per run. First prove that a Debug compile error still fails the run.
   - *Decided, low priority:* the hook test section `mutateLeftovers` gets shorter. It took 83 s alone in the slow power mode, so it probably sets the length of the whole self-test, in CI too.
   - *Changes:* `verify.ps1` with its description, its sections in the hook self-test, `test-mutate.mjs`, and the lines in the skill `finish-step` (item 3) and in `docs/CONVENTIONS.md` that ask for a Debug build.
6. **Do the project agents have the right names, number and content?** Mostly. The number is right; one name, one missing review and some outdated content are not.
   - *Decided:* `test-writer` becomes `tester`. About $19 of the $50 that its 46 logged runs cost went into writing tests, the rest into end-to-end runs, mutations and browser checks. `test-runner` would suggest running the suite, which `verify.ps1` does. Finished step files keep the old name.
   - *Decided:* `plan-reviewer` stays apart from `code-reviewer`. The push gate accepts an `APPROVE` from any agent called `code-reviewer`, so an approved plan could count as approved code.
   - *Decided:* `ledger`, `backend-implementer` and `frontend-implementer` stay apart. All start at about 21k to 23k tokens, of which their own files are only about 1k to 2.5k, so merging saves nothing. It would lose the separate turn limits and cost figures, and the clear rule that `ledger` owns what changes financial history.
   - *Decided:* `plan-reviewer` checks every C step once, before code is written. Today `run-plan-step` calls it only when a C step was changed, although its own description says every C step; no run of it is logged yet. Expected cost: about $1.30 per review, the average of a `code-reviewer` run. M and R steps get none. After one stage, check whether it found anything useful.
   - *Decided:* bring the agents up to date. `code-reviewer` never mentions the Accounts context. `frontend-implementer` looks for endpoints only in Budget's contracts, and its menu order lacks Reports and lists Investments, which does not exist yet.
   - *Decided:* one shared list of what a new entry type must touch, with a section for Accounts, instead of a copy each in `ledger` and `code-reviewer`.
   - *Decided:* the guidance check fails when an agent names a type or path that no longer exists. It cannot notice a missing context, so the last step of each stage also updates the agents.
   - *Decided for now:* no separate Investments agent; `ledger` is extended instead. The phase 3 plan decides finally.
   - *Changes:* the agent files (`planner.md` still expects an Investments specialist), `run-plan-step` (phases 1 and 4), `finish-step`, `CLAUDE.md`, `guidance-check.mjs` with its tests, and the hook tests and scripts that name `test-writer`. The usage logs keep the old name, so a report over both must join them.
7. **Is the CI pipeline good and convenient enough for a financial project?** Yes, with four gaps. Seven checks are required on `main`, and nobody can bypass them. A pull request takes about 3 to 5 minutes, and all 38 completed pull request runs of 24 to 31 Dec 2026 were green. The changes, the most important first:
   - *Decided:* a weekly test backs up an invented throwaway database, restores it and compares the two. No automated test of this was found. `backup-local.ps1` may need changes to run on Linux.
   - *Decided:* the end-to-end suite runs on every pull request, in parallel. Today it runs weekly, so a broken published app can stay on `main` for up to a week. It takes about 6 minutes, so a pull request waits 1 to 2 minutes longer. It becomes a required check only after a stage without false alarms.
   - *Decided:* the random-history tests (CsCheck) run for a few minutes each week. Today the longer run (20 seconds) is only made by hand, in steps that change Budget.
   - *Decided:* Dependabot waits about 7 days before it proposes a new version; security fixes still come at once.
   - *Decided:* GitHub enforces that actions are pinned to a commit SHA, as ours already are.
   - *Decided:* `hygiene.mjs` also runs in CI. Today it runs only locally, so a push from Rider skips it. In CI it cannot prevent a leak, but it blocks the merge and shows it. The check for the developer's own e-mail address and home folder works only locally.
   - *Decided:* the hook self-test (81 of about 262 seconds) moves from `Build and test` into a parallel job of its own, which is required too. `Build and test` then takes about 3 minutes.
   - *Decided:* the full run on `main` after a merge stays, although it repeats the pull request's checks.
   - *Left out:* a coverage percentage, because mutation testing says more. Deployment, signed builds and a component list (SBOM) wait for phase 6.
   - *Changes:* `ci.yml` (its first comment also names two required checks instead of seven), `scheduled.yml` (new jobs also go into the `needs` of its last job), `dependabot.yml`, `backup-local.ps1` if needed, and `docs/CONVENTIONS.md` ("CI"). In the GitHub settings, by the developer or with their approval: the required checks and the SHA pinning.

Seen in the token analysis, not decided: caches that expired inside subagents (after 5 minutes) cost about $19 of the $380, half of it in `code-reviewer`.

## Architecture and roadmap

From the developer, decided 31 Dec 2026.

1. **Does the architecture fit the project, or does it need refactoring?** It fits; no large refactoring. The journal with replay gives a history that can be audited, the contexts reference only each other's `Contracts`, and replay is fast enough: 70 ms for the overview and 79 ms for a command with 6,156 entries (`docs/testing/test-audit.md`). MongoDB, serverless, the separate contexts and replay stay.
   - *Decided, for this stage:* one shared write path. `JournalWriter` (Budget) and `AccountsJournalWriter` repeat the same order of steps and the same repeat checks, and the crypto and stock journals would add two more copies. Each context keeps its own rules and invariants. No stored data and no behaviour changes.
   - *Decided, for the phase 3 plan:* settle what happens when linked ledgers disagree. Example: a deposit into an investment bucket is spent on crypto and then reversed. Budget would accept the reversal, but the portfolio's cash would go below zero, and an event handler runs too late to refuse it. No rule for this was found in ARCHITECTURE 2.3, 4.9 and 5. No context uses the outbox yet, so phase 3 is its first real use.
   - *Decided, for the phase 3 plan:* asset quantities get a type of their own. `Money` relies on a fixed list of currencies; coins and shares do not belong there.
   - *Decided:* the largest screens (`AllocatePage`, 999 lines; `AddEntryPage`, 706) are split when they are next changed, not in a step of their own.
   - *Changed by the developer on 1 Jan 2027:* they are split in a step of their own, step 16 of stage 2c, right before both change in one merge ([E18](stage-2c/decisions.md#e18)).
   - *Decided, for phase 5:* measure replay again, because imports can multiply the number of entries.
   - *Changes:* a step in this stage's plan for the write path, with ARCHITECTURE 2.3, `docs/DECISIONS.md`, `.claude/rules/backend.md` and the `ledger` agent. The rest is input for the later plans.
2. **Can the app become a professional tool for capital management?** For the owner's own capital, yes, and the order of the phases stays. For other people's capital, not by this plan alone. That would be another product: clients, roles, approvals and an audit log; probably licences (in the EU MiFID II, MiCA and PSD2) and duties under GDPR, to be checked with a lawyer; paid price data; support.
   - *Decided:* the aim is professional quality for one owner. Whether to serve other users is decided after phase 6, and nothing is built for it before.
   - *Decided:* time-weighted return, XIRR and drawdown move from "Later" to phase 3. ARCHITECTURE 13.3 says that they need no model change.
   - *Decided:* comparison with a benchmark, risk and concentration, and rebalancing hints come at the end of phase 4.
   - *Decided:* closed months, reports as known on a date (every entry stores `RecordedAt`) and the tax report come after phase 5 and before phase 6.
   - *Changes:* ARCHITECTURE 5.5, 8 and 13, with rows in `docs/DECISIONS.md`, in the first step of this stage.

## Main functionality

From the developer, decided 31 Dec 2026. The list is complete for now; later questions are added when they come up.

1. **Why do the time zone and the number format offer only one option each?** It is a bug, seen by the developer in Settings. The full lists exist, but `MudAutocomplete` searches for the text already in the field when it opens (`Strict` is on by default), and that hides the other options. The cause comes from reading the code and is not yet reproduced. By that reading the format field would show no option at all, because its label (`Polish (Poland) · pl-PL`) matches neither the name nor the code alone, so check that field first.
   - *Decided:* fix it in this stage. Opening either field shows all options, and typing filters them.
   - *Decided:* an owner still has one saved time zone and one format. The time zone decides which day is "today", and one format keeps a number such as `1,234` from being read in two ways.
   - *Changes:* `SettingsForm.razor` (probably `Strict="false"` on both fields), with a browser test that opens both filled fields and expects more than one option. No stored data changes.
2. **Why does an empty form open after saving?** On purpose, for *Add entry*: it was decided in phase 1a, to copy many entries quickly from the spreadsheet (`docs/DECISIONS.md`, "Entries are added on one page with a summary step"). In everyday use it is in the way. Three forms do it: *Add entry*, *Allocate* and *Record balances*. The others already go back or stay on their list (the adjustment from Reconcile, *Pause plans*, *Resume plans*, the dialogs), and Settings stays on its own page; they do not change.
   - *Decided:* after saving, *Add entry* and *Allocate* return to the screen where the owner started, for example Plans after *Contribute* or Loans after *Repay*. Without a known starting screen they go to Overview.
   - *Decided:* *Record balances* goes to Accounts, or back to Reconcile when it was opened from there.
   - *Decided:* the message that it is saved appears on the screen it returns to.
   - *Decided:* *Add entry* and *Allocate* get a second button, *Confirm and add another*, which keeps today's behaviour for several entries in a row. *Record balances* gets none.
   - *Changes:* `AddEntryPage.razor`, `AllocatePage.razor`, `RecordBalancesPage.razor`, the links that open them, the resource texts, `docs/DESIGN.md` (one rule for all forms), the row in `docs/DECISIONS.md`, and the browser tests that expect the form to stay open. For the plan: how a form knows its starting screen, also after a reload and from *Add entry* to *Allocate*. No stored data changes.
3. **Why do messages such as "Deposit saved" not close, and should old ones be kept in a menu?** MudBlazor closes a message after 5 seconds, but by default one with a button stays until it is closed by hand. Three messages have a button: those of *Add entry*, *Allocate* and *Record balances*. Found in the code and MudBlazor's documentation, not timed in the browser.
   - *Decided:* a message with a button closes after 10 seconds; the others keep 5 seconds.
   - *Decided:* the button *Overview* stays only after *Confirm and add another* (point 2). *Reconcile* stays on the message of *Record balances*, except when the form was opened from Reconcile.
   - *Decided:* the message says what was saved, for example "Deposit saved: 500.00 PLN to Car". The plan settles the text for each kind of entry, for allocations and for balances.
   - *Decided for now:* no menu that stores messages. They only confirm a success, errors appear on the form or page, and the Journal already is the history of entries. A second history could disagree with it.
   - *For the plans of phases 3 and 5:* a message centre may make sense once the app reports what the owner did not just do, such as a failed price update or import drafts to confirm.
   - *Changes:* the message settings in `Program.cs` or one shared helper, the three pages, the resource texts, and `docs/DESIGN.md` 9 ("Success feedback is a short snackbar"), with a browser test that a message with a button closes by itself. Amounts in messages go through `MoneyFormatter`. No stored data changes.
4. **Can a bucket hold several currencies?** Not today: a bucket has one currency that cannot change (ARCHITECTURE 3 and 4.1), and its home accounts must be in it (C24). This changes. One purpose, such as a cushion in PLN and EUR, should not need two buckets.
   - *Decided:* a bucket holds a separate amount per currency. These amounts are the truth; an entry is made in a currency that the owner chooses.
   - *Decided:* the bucket's currency becomes a display currency, which can be changed at any time and changes no entry. The total in it is converted at read time with our rates, shows the rate date and is never stored.
   - *Decided:* no currency of a savings bucket goes below zero. Spending a currency that the bucket does not hold needs an exchange inside the bucket first, with both real amounts.
   - *Decided:* a limit that is reached only because rates moved is no error. The bucket then shows that its limit is reached. Money that the owner puts in or allocates is still checked against the limit.
   - *Rejected:* one currency per bucket with a group and a shared total. The owner would still manage two buckets, with separate plans and limits.
   - *Decided:* a payment in another currency counts towards a plan or a loan like one in its own currency, converted at the current rate. Before saving, the form shows which plan or loan it counts for and the converted amount, and the owner confirms it.
   - *Decided:* the owner chooses what happens to such a payment: the money stays in its currency, or it is converted and placed in an account of the other currency.
   - *Decided:* plans and limits keep the currency they were set in. Changing the display currency changes nothing in them; the converted value may be shown next to it.
   - *For the plan:* the converted amount is saved with the entry, so that a later rate changes no past month (invariant 6).
   - *Decided:* the suggested rate is the one of the payment's date; for a payment dated today that is the current rate.
   - *For the plan:* a loan repaid in another currency also exchanges money inside the lender: its debt in one currency falls while another currency arrives. Without that, `Available` in the loan's currency would show money that is not there (invariant 2). Such loans were listed as "Later" in the stage 2 plan.
   - *For the plan:* old entries need no transition (point 5). A plan's months are capped by the limit in replay, which may then need past rates. (`Unallocated`: decided in point 6.)
   - *Changes:* ARCHITECTURE 3, 4, 7, 8 and 13 with rows in `docs/DECISIONS.md`; the line "Each bucket has its own currency" in `CLAUDE.md`; balances, plans, limits, goals, loans, allocation, reconciliation, reports and most screens. Probably the largest change of this stage, and it comes before phase 3.
5. **Should an entry name the account where the money is?** Yes, and now, not in phase 5a. This replaces C3 and the stages of C25, and changes C21.
   - *Decided:* the owner chooses the account by hand on every entry that moves money, a borrow included; the amount of the bucket in that account changes with it. The app then shows where each bucket's money is.
   - *Decided:* when real accounts are connected later, their balances are compared with these amounts and the app shows the differences.
   - *Decided, the account of each entry:*
     - opening balance, deposit, spend, adjustment: one account;
     - transfer between buckets, `Unallocated` included: the account that the money is in. It stays there unless the owner chooses another one to receive it;
     - borrow: the lender's account, whose amount falls; into another bucket, as for a transfer;
     - repayment: the account it is paid from and the one where the lender receives it;
     - new, a move inside one bucket: from one account to another, also for a cash withdrawal or a currency exchange.
   - *Decided:* an account has one currency, so choosing the account chooses the currency.
   - *Decided:* the account is required, and the form preselects it when only one is possible. With optional accounts the amounts could not be trusted.
   - *Decided:* the amount of a savings bucket in one account never goes below zero.
   - *Decided:* money can be converted wherever it moves between accounts of different currencies, inside a bucket or between buckets. The form suggests the current rate. The owner can type the rate or either amount instead, and the form calculates the rest. The amounts that the owner confirms are what is stored; without a rate from the provider they are typed.
   - *For the plan:* a conversion with a past date. Point 4 decides the rate of the date for payments; the same fits here.
   - *Decided:* reconciliation compares, for each account, what the buckets should have there with the recorded balance. Home accounts and groups (C24) are then hardly needed, except perhaps to preselect the account.
   - *Decided:* no transition for old entries. The developer has no real data in the app and starts with an empty database, which the developer clears. Whether the migration of C23 is still needed is for the plan.
   - *Not covered:* daily spending from money outside the buckets. On a spending account it only shows as unbudgeted money.
   - *Changes:* ARCHITECTURE 4, 7, 8 ("Later" and phase 5a), 9 and 14 with rows in `docs/DECISIONS.md`; every entry that moves money, its form, the Journal, allocation, reconciliation and the Accounts tab. To be planned together with point 4.
6. **What else do points 4 and 5 change?** The two are one redesign of the budget core. It gets its own block of steps, after the small fixes of points 1 to 3.
   - *Decided, archiving an account:* it is also refused while a bucket still has money there, not only while its recorded balance is above zero.
   - *Decided, reversals:* a reversal that would leave a savings bucket below zero in an account is refused, and the message names the entry to reverse first.
   - *Decided, allocation:* one payment has one source account. The money stays there; moving a part to another account is a separate step.
   - *Decided, `Unallocated`:* there is one, which holds several currencies like any other bucket, instead of one per currency.
   - *Decided, investment buckets:* their entries name accounts too, so money that is still at the bank is visible. Exchange and broker accounts still come in phase 3.
   - *Decided, first setup:* accounts exist before the first entry. The app guides the owner: settings, accounts, buckets, opening balances.
   - *Decided, conversion fees:* the fee of a transfer stays, and a move inside a bucket gets one too.
   - *Decided, reversing an allocation:* the owner can reverse a whole allocation in one action, all or nothing. Reversing a single entry stays possible.
   - *Decided for now, accounts below zero:* an account balance stays at zero or above. An overdraft or a credit card needs its own rules for debt.
   - *Follows, screens:* each bucket shows its converted total and its amounts per account; the Accounts tab shows which buckets have money in an account; the Journal shows the account and can be filtered by it.
   - *Follows, reports, charts and CSV:* a bucket's history needs past rates, and a change caused only by rates is shown apart from payments. Plan reports show the original and the converted amount of a payment in another currency.
   - *Follows, a missing rate:* of the figures shown, only the converted ones are left out, with their reason, as today.
   - *For the plan:* what a check against the limit, and a payment that counts in another currency, do when there is no rate.
   - *Follows, support:* the example data, the automatic tests (the random histories of `BudgetModelTests` too) and `docs/GETTING-STARTED.md` are rewritten for the new model.
   - *For the plan:* Budget and Accounts are separate ledgers, so an account can be archived while an entry that names it is being written. The plan settles how that is prevented or shown.

## Left open by stage 2

Collected on 31 Dec 2026 from the step files' notes and the stage 2 plan's "Deliberately deferred". The first two lists go into this stage's plan; the developer's own checks come later and do not hold it up.

**To build or fix**
- The tooltip of the donut at 1280 px is cut off with a very long name and a very large amount; the month labels of charts overlap at 360 px when amounts are in the millions (step 33, decision 12).
- After a refused save the keyboard focus can be lost, and "Resume all" has no focus test (step 33).
- A missing rate of a currency that holds nothing leaves the Overview without a converted total, but not the Allocation report (step 33). Settle it with point 4: such a currency needs no rate.
- "Repay all" for a lender with more than 50 open loans cannot be done in one payment. The form explains it, and the owner can repay loans singly (steps 12 and 13). The plan says whether more is worth building.

**To check**
- That the browser tests of step 32d which were only read can really fail (tests 4 to 6 and 8 to 11 and parts of 7), for those that survive the redesign; and that a run across midnight does not fail by accident.
- The weekly job "Tests on the newest MongoDB" on 4 Jan 2027: its container once exited for an unknown reason (step 33).

**Checks by the developer, later**
- A real phone, keyboard only, a screen reader, and a CSV with Polish letters opened in Excel (step 33). Most screens change in this stage first.
- A real scheduled backup from the Task Scheduler (step 2), before real data is entered.

**Deferred in stage 2 and now part of this stage** (points 4 and 5): the account on every entry, amounts per bucket and account, payments across currencies for loans, reversing a whole allocation.

**Still deferred:** loan interest; account balances below zero; notifications; a remainder rule per bucket; a date format apart from the number format; translations; automated accessibility checks and pixel comparison; the full JSON export; imported balances, account transactions and spending categories (phase 5); asset accounts (phase 3); a closed month (after phase 5, "Architecture and roadmap" 2); and the rest of the stage 2 plan's "Deliberately deferred", unchanged.
