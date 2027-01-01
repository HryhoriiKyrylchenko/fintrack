# Stage 2c: decisions E1 to E28

The full decisions behind [the stage 2c plan](../stage-2c-plan.md). The input is [before-phase-3.md](../before-phase-3.md), where the developer decided most of it on 31 Dec 2026. Each decision here says which part was **decided** there and which part is **settled by this plan**, with the options, and is approved with the plan. The plan's own nine questions were answered by the developer on 1 Jan 2027; those answers are marked with that date.

Words used below: a **place** is one bucket in one account. **Held** is the amount in a place. The **target currency** is the currency of a plan, a loan or a limit. A **credit** is what a payment counts for in the target currency.

<a id="e1"></a>
## E1. Order and size of the stage

**Question.** In what order do workflow, small fixes, the shared write path and the redesign go?

- *Decided:* small fixes come before the redesign, and the redesign is one block.
- *Settled:* workflow and CI (steps 2 to 6), small fixes (7 to 9), shared write path (10), redesign (11 to 30), closing (31 to 33).
- *Why workflow first:* every later step pays for the slow self-test, the second Debug build, the reading and the token record. The end-to-end suite on every pull request (step 5) protects the redesign, which changes almost every screen.
- *Why the write path before the redesign:* step 11 adds account checks to the writer. The repeat check and the order of steps should exist once before that. The code supports this: `JournalWriter` and `AccountsJournalWriter` share the shape check, draft check and repeat check almost word for word.
- *How the redesign stays green:* **widen, move, narrow**, twice.
  1. *Accounts (11 to 20).* The back end accepts an optional account; all forms that move money send it from one merge on (step 17); the tests follow (19b); then it becomes required and the old parts go (20).
  2. *Currencies (21 to 30).* Every reader learns to show several currencies while each bucket still has one; then the back end lets a bucket hold several (24) and the screens offer it (24b); then payments, limits and allocation learn to convert.
- *Decided by the developer, 1 Jan 2027:* one stage, with a checkpoint after step 20.
- **The checkpoint is a stop.** After step 20 the app is complete with accounts and one currency per bucket. No agent starts step 21. The developer uses the app first, then decides whether steps 21 and later go on as planned, change (`planner`, rescope) or wait. The decision is written into the Result note of step 20. Waiting means a pause, not an end: the exception of E2 stays open and no real data is entered until the developer decides otherwise.

<a id="e2"></a>
## E2. Contracts V1 and stored shapes are replaced in place, once

**Question.** ARCHITECTURE 2.6 says that a removed or renamed property is a `V2`, and 2.2 says that a changed stored shape needs an upcaster. The redesign removes and renames both.

- *Option A:* `V2` beside `V1`, and upcasters. Cost: two sets of DTOs and mappings for a client that does not exist, and an upcaster that would have to invent an account for each old entry.
- *Decided by the developer, 1 Jan 2027:* option B; the database is cleared after steps 20 and 24, and no real data is entered before step 33.
- *Option B:* change `V1` and the stored shapes in place, as one recorded exception for stage 2c. The Api and the Web app ship together, there is no other client, and there is no real data.
- *Limits of the exception:*
  - It ends with step 24. From then on both rules hold again without exception, and step 33 says so in ARCHITECTURE.
  - `schemaVersion` stays 1. Strict reading refuses an old document because a required element is missing, so nothing old is misread.
  - Every changed shape gets a new raw-BSON test in its step. Old raw-BSON tests are changed, not kept beside the new ones, only in the steps whose file says so.
  - Steps that do not say so stay additive (optional elements, `MapOptional`, new properties last).

<a id="e3"></a>
## E3. No transition for old entries; the C23 migration and its tool go

- *Decided:* the developer has no real data, clears the database and starts empty.
- *Who and when:* only the developer clears `fintrack`, with the app stopped, **after merging step 20 and again after merging step 24**, before starting that build. Both steps change stored shapes. Agents never touch it; tests and end-to-end runs use throwaway databases as always. Until step 33 is merged the developer enters no real data.
- *What happens without clearing:* after step 20, reading an entry without an account fails (500) and writes nothing. After step 24, the new unique index of `Unallocated` or strict reading fails. No figure is ever wrong.
- *Backups of stage 2* can only be read by a build from before step 20. GETTING-STARTED says so.
- *The C23 migration:* not needed. It would move accounts into a database whose entries the new build refuses. Step 10b, before the first shape changes, deletes `src/Tools/FinTrack.Tools.Migrate`, `tests/FinTrack.Tools.IntegrationTests`, `MigrationPremiseTests`, `MigrationWindowFunctionTests`, the GETTING-STARTED section and `scripts/dev/api-fingerprint.ps1` if nothing else uses it. The backup marker's `ledgerHeads` stay: step 6 uses them.
- *The rules:* the principle "a recorded one-time migration proven by replay" stays in ARCHITECTURE 2.2 and CLAUDE.md rules 5 and 9, because the engine move still needs it. The text about C23 becomes history. The guard role `Tool` stays in the architecture test (it costs nothing and a later migration needs it).
- *The append-only rule is not touched.* Clearing a database without real data is not an operation of the app.

<a id="e4"></a>
## E4. The target model: what a bucket holds, and the invariants

State per bucket, by replay only:

- **One account holds money of many buckets, and one bucket has money in many accounts,** as in real life. Neither side limits the other.
- **Held (bucket, account):** `Money` in the account's currency. Money that arrives raises it, money that leaves lowers it; a loan given out lowers it.
- Per currency of the bucket:
  - `Available` = the sum of Held over the accounts in that currency.
  - `OutstandingPrincipal` = principal lent and not yet repaid, in the loan's currency.
  - `NetContributed` = opening + deposits + transfers in + borrowed in + adjustments up + moves in - spends - transfers out - repayments paid - adjustments down - moves out. A borrow or a repayment does not change it for the lender, except a repayment in another currency ([E10](#e10)). In words: what the bucket would hold if every loan in that currency came back.
- `BudgetState` tracks Held, `NetContributed` and `OutstandingPrincipal` separately, so that invariant 2 is a real check and not a definition.

**Invariants (ARCHITECTURE 7):**

- 1 becomes: *Held of a savings bucket is never below zero in any account, at any point of the replay order.* It implies the same for each currency.
- 2 holds per bucket and currency: `Available = NetContributed - OutstandingPrincipal`.
- 4 holds in the loan's currency.
- 6 holds for every change that the owner makes. How a finished month is judged also depends on the official rate of its last day ([E11](#e11)); no amount of money does.
- 8: a bucket is empty only when `NetContributed` is zero in every currency **and** every place is zero (`bucket.not_empty`). An account with bucket money cannot be archived ([E6](#e6)).
- 10: state comes from the journal **alone**. Balances, loans and credits need no rate. What a plan's month asks for in a bucket with a limit and several currencies also takes published rates, as a parameter like the day; replay never looks one up.
- 11: no sum across currencies without a conversion that names its rate.
- New 14: all entries that name one account use one currency. The writer checks it against the account. Replay throws when it finds two (a bug, not a business rule).

**Errors:** `bucket.insufficient_funds` keeps its meaning and gains the parameter `accountId` beside `date`.

<a id="e5"></a>
## E5. Entry types and their fields

*Decided:* which accounts each entry names. *Settled:* the fields.

| Type | Fields besides the common ones |
|---|---|
| `OpeningBalance` | `bucketId`, `accountId`, `amount`. At most one effective per place (today: per bucket). |
| `Deposit` | `bucketId`, `accountId`, `amount`, `planId?`, `planAmount?`, `paidAmount?` ([E9](#e9)) |
| `Spend` | `bucketId`, `accountId`, `amount` |
| `Adjustment` | `bucketId`, `accountId`, `amount`, `direction` |
| `Transfer` | `fromBucketId`, `fromAccountId`, `toBucketId`, `toAccountId`, `fromAmount`, `toAmount`, `fee?`, `rate`, `planId?`, `planAmount?` |
| `Move` (new) | `bucketId`, `fromAccountId`, `toAccountId`, `fromAmount`, `toAmount`, `fee?`, `rate` |
| `Borrow` | `lenderBucketId`, `fromAccountId`, `principal`, and into a bucket: `toBucketId`, `toAccountId`, `toAmount`, `fee?`, `rate` |
| `Repayment` | `loanId`, `toAccountId`, `toAmount`, `principal`, and from a bucket: `fromBucketId`, `fromAccountId`, `fromAmount`, `fee?`, `rate` |
| Any that adds money to a bucket or pays from an investment bucket, `PlanCreated`, `LimitChanged` | `rates?`, only a rate that the owner typed ([E11](#e11)) |

- **`Move` is its own type,** not a `Transfer` with one bucket. A transfer can pay a plan and is checked against a limit; a move does neither. Two different accounts are required (`move.same_account`). It covers a cash withdrawal, a bank transfer between own accounts and an exchange. It may be used on every bucket, `Unallocated` and investment buckets included.
- **Amount rules, one for all two-sided entries** (`Transfer`, `Move`, `Borrow` into a bucket, `Repayment` from a bucket):
  - `fromAmount` is everything that leaves, fee included. `fee` is in the source currency, above zero and below `fromAmount`. For a borrow, `principal` is the `fromAmount`: the owner owes back all that left the lender.
  - Same currency: `toAmount = fromAmount - fee` exactly. Other currency: both amounts as confirmed.
  - `rate = toAmount / (fromAmount - fee)`, derived, 12 decimals, for display.
  - The existing codes stay for transfers. The shared check is one Domain function; the new entries use `move.*`, `borrow.*` and `repayment.*` with the endings `fee_exceeds_amount` and `amounts_inconsistent`.
- Amounts must be in their account's currency (`account.currency_mismatch`).
- **Expand phase:** in steps 11 to 19 every account field is optional and `null` is a place of its own ("no account"). All rules hold for that place too, so there is no special case; a `Move` from it into an account is allowed. While a bucket has money there, the forms offer "No account" to pay from, so money from before step 17 stays usable. Step 20 makes accounts required and removes the place.

<a id="e6"></a>
## E6. How Budget knows accounts, and the race with archiving

**Reading.** A new query `GetAccountDirectory` in `Accounts.Contracts` answers ID, name, currency, purpose and status of every account, archived ones included. It replays nothing and needs no settings. `JournalWriter` sends it after reading its own state. Checks, after the repeat check, per account in the entry's field order: `account.not_found` (404), `account.archived` (422), `account.currency_mismatch` (422). The entry stores the ID and the amount's currency, so replay never needs Accounts (rules 3 and 7).

**A repeated command** is recognised before these checks, so it still succeeds after the account was archived.

**Archiving.** A new query `GetAccountHoldings` in `Budget.Contracts` answers per account the buckets with a non-zero place (today, all kinds of bucket, archived ones included). It never asks Accounts, so there is no circle. `ArchiveAccount` refuses with the new `account.holds_bucket_money` (422), after `account.not_empty`.

**The race.** Budget reads "active", Accounts archives, Budget commits. The two ledgers have separate versions.

- *Decided by the developer, 1 Jan 2027:* option A.
- *Option A: show and repair.* The window is a few milliseconds and one owner would have to do both at once. If it happens, no amount is lost or wrong: the entry is valid, the place counts, and reconciliation lists the account. The overview's "Needs attention" gets an item `ArchivedAccountHoldsMoney` (account and buckets) whose action unarchives the account.
- *Option B: prevent.* A list of closed accounts inside Budget, written before Accounts archives. Cost: a second truth, a write across contexts that rule 8 allows only through the outbox (which is late by design), and repair code for a half-done archive.
- *Option C: one transaction over both ledgers.* Breaks rules 3 and 7.
- *Option D: mark the account "closing", then ask Budget.* The developer first preferred to prevent the case completely. This would do it: Accounts marks the account as closing, then directly asks Budget to raise its ledger version and to check for money, so a crossing entry conflicts, runs again and is refused. It needs an exception to rule 8, because one context would order another to write. **Rejected by the developer for that reason.**

A test forces the order with a hook in the fake ledger: the entry is stored, the attention item appears, unarchiving removes it.

**Other cases.** Reversing an entry that names an archived account is refused with `account.archived`, as for a bucket. An archived account can be named by no new entry whatever its date. Unarchiving is always possible, unless the name is taken (`account.name_taken`).

<a id="e7"></a>
## E7. Several currencies, the display currency, one `Unallocated`

- *Decided:* separate amounts per currency; a display currency that can be changed at any time and changes no entry; one `Unallocated`.
- `Bucket.currency` becomes `displayCurrency`. `SetBucketDisplayCurrency` (`POST /v1/buckets/{id}/display-currency`) is a document edit like `SetBucketPriority`: `bucket.not_found`, `bucket.archived`; the same value writes nothing. It is allowed on `Unallocated` too. A repeated `CreateBucket` compares the display currency as today it compares the currency.
- `Unallocated`: one per owner, still created by the first command that needs it, with the reporting currency as display currency. The unique index becomes owner and system role. Requests name it with `unallocated: true` (`fromUnallocated`, `toUnallocated`) instead of a currency.
- `bucket.currency_mismatch` disappears for entries: the account decides the currency. A plan's new amount in another currency than the plan is `plan.currency_mismatch`; the same for a loan's repayment plan, `loan.currency_mismatch`. A limit may be set again in another currency: that is a new limit.
- **The display currency is never the currency of an amount.** An amount takes it from its account, plan, loan or limit. Only two forms let the owner choose one: a new plan starts with the display currency; a limit starts with the currency of the limit in force, else with the display currency, and the dialog says when the currency changes. So a changed display currency can never turn 20,000.00 PLN into 20,000.00 EUR (step 24b).

<a id="e8"></a>
## E8. Conversions: suggested rates, typing, rounding

- *Decided:* the form suggests the rate of the entry's date; for today the current one. The owner can type the rate or either amount. The confirmed amounts are stored.
- **`GetConversionRate`** (`GET /v1/rates?from=&to=&on=`): the rate, its rate date and its `source`, in a 200 answer: `Official`, `LastKnown` or `None`, by the one rule of [E11](#e11) for the rate of a day, also for today (until step 27b without typed rates, which do not exist before). A day after today is `entry.date_in_future`.
- **One new method in the provider, `GetKnownRatesAsync(days, pairs)`** (step 22): for each day and pair of currencies the official rate, or the last known stored one, or none. Each answer has the rate, its date, `source` (`Official`, `LastKnown`, `None`) and `isFinal`: official, and the asked day is before today in UTC. Today's rate is `Official` and not final. Entries, suggestions and `LimitRateNeeds` look at `source`; a finished month is preliminary unless its rate is final. At most one request to the source per call, and a pair without a rate does not hide the others. The two existing methods stay as they are.
- **Without an official rate for the day** the form proposes the last known rate with its date and says so. Without any, both amounts are typed.
- **The same pattern for limits and for credits, with one difference.** For a limit ([E11](#e11)) the server uses the last known rate when the field is empty. For a payment that counts for a plan or a loan ([E9](#e9), [E10](#e10)) only the form does: it fills in the converted amount from that rate, and the request always carries the amount. The credit is an amount of money that counts for good and that the owner must see and confirm; the server never invents one. Without any known rate both need the owner's input.
- **The form's arithmetic** is one plain class in the Web app, `ConversionInput`: three fields (left amount less fee, rate, arriving amount). Typing one recalculates the one that was not typed last. An amount is rounded once with banker's rounding at its currency's precision (JPY: whole yen). The rate field shows 6 significant decimals; the stored rate is derived from the amounts.
- **The server checks no "plausible rate".** The amounts are the truth. The form warns, without blocking, when the rate differs by more than 10 % from the suggestion: a slipped decimal is the likely mistake.
- Amounts that round to zero (1 JPY to EUR is 0.01, but 1 JPY to a tenth of it is 0) are refused by the existing `money.amount_not_positive`.

<a id="e9"></a>
## E9. A payment that counts in another currency: plans

- *Decided:* it counts at the rate of the payment's date, the owner sees and confirms the converted amount, and it is saved with the entry.
- A plan has the currency of its first amount. A bucket may have plans in different currencies.
- **Field:** `planAmount`, the credit in the plan's currency. Required and above zero when the arriving amount is in another currency (`plan.amount_required`); refused when it is in the same one (`plan.amount_not_allowed`). Then the arriving amount itself is the credit. `PlanSchedule` sees credits only, so its arithmetic does not change and a later rate changes no credit.
- **The owner's choice** (keep or convert):
  - *Keep:* the money arrives in an account of its own currency, with `planAmount`.
  - *Convert, from a bucket:* a `Transfer` with two amounts into an account of the plan's currency. No `planAmount`.
  - *Convert, from outside:* a `Deposit` of what arrived in the account. `paidAmount` optionally records what was paid (another currency than `amount`). It moves no money and is shown in the Journal and the plan report. Without it, the decided "original and converted amount" could not be shown for this case.
- *Decided by the developer, 1 Jan 2027:* a converted deposit stores `paidAmount`. It is allowed on any deposit, and only on a deposit.

<a id="e10"></a>
## E10. Loans across currencies

- *Decided (for the plan):* a loan repaid in another currency also exchanges money inside the lender.
- A loan's currency is that of the lender's account. One lender may have loans in several currencies.
- `Repayment.principal` is the credit in the loan's currency, always stored. With the same currency it equals `toAmount` (`repayment.amounts_inconsistent` otherwise).
- Effect on the lender: `OutstandingPrincipal` in the loan's currency falls by `principal`; Held in `toAccountId` rises by `toAmount`. Same currency: `NetContributed` does not change. Other currency: `NetContributed` falls by `principal` in the loan's currency and rises by `toAmount` in the other. So `Available` in the loan's currency does not move, which is right: no money arrived there.
- Example: 400.00 PLN lent, repaid with 100.00 EUR that count as 430.00 PLN: refused, above the outstanding principal (invariant 4). With `principal` 400.00 the loan closes and the lender holds 100.00 EUR.
- The repayment plan stays in the loan's currency and counts `principal`.
- `repayment.from_lender` and `borrow.same_bucket` stay.

<a id="e11"></a>
## E11. Limits when a bucket holds several currencies

- *Decided (record):* a limit keeps its currency; money put in or allocated is checked; a limit reached only through rates is no error and is shown.
- *Decided by the developer, 1 Jan 2027:* the current month and all future months use **today's** rates, so a plan asks again until the target is really reached.
- *Decided by the developer, 1 Jan 2027:* a **finished month uses the official rate of its last day**. Reason: no amount of money changes, only how a plan's month is judged.
- *Decided by the developer, 1 Jan 2027:* a missing rate is asked for, but the field is optional: left empty, the last known rate is used and shown. Only without any known rate must one be typed, else the entry is refused.

### One rule for every day

"The rate of a day" for a pair of currencies is the first of:

1. **official:** the provider's rate for the day; on a weekend or holiday the last one published before it (`GetRatesOnAsync`, the rule of the reports since plan 2 C5);
2. **last known:** the newest known rate on or before the day, among the stored provider rates and the typed ones (on the same date the provider's counts); without one, the first known after the day;
3. **none.**

| For | Day |
|---|---|
| a finished month M: what each plan asked for, its shortfall, "reached since" | M's last day |
| the current and later months: what is asked, due, prepaid, goal, forecast, `limitReached` | today |
| the check of a new entry against the limit | the entry's date |

- A finished month with the last known rate is **preliminary** and says so, with the rate's date. It settles by itself on the first read after the official rate arrives.
- A finished month is preliminary until its rate is **final** ([E8](#e8)): official, and its last day before today in UTC. Before that, the day's rate may still be published.
- Of several typed rates of one date, the last in replay order counts; for its own check, a command's own typed rate counts first. A typed rate serves both directions. A stored rate of a pair comes from the newest set that holds both currencies, never from two sets.
- "On or before the day" keeps a preliminary month steady: the rates of later days do not move it.
- The reports use the same method and the same last day, so a plan's month and the monthly report agree. One difference stays: a report leaves a gap where the official rate is missing (ARCHITECTURE 13.4), while a plan's month uses the last known rate and is marked.
- **None:** the cap of that plan is not applied, and the answer says why (`fx.rate_unavailable`). It can happen when the rate store was emptied and the source cannot be reached, or after a reversal: of the entry that held the only typed rate, or of a spend that brings a currency back. Otherwise an entry that needs such a rate is refused. Nothing throws.

### How the rates reach the calculation

**Domain gets a value `LimitRates`** and never looks up a rate. It holds today, the rates of today, and for each finished month those of its last day, each with its date and whether it is official. It is an explicit parameter, like the day, and no part of `BudgetState`.

| Takes `LimitRates` | Never depends on a rate |
|---|---|
| `PlanCap.RoomIn`, `Accrual`, `Standing`, `Periods`, `StandingAt`, `ActivityIn`, `ShortfallAt`, a waiver's effective part, `LeftToSettle`, `FirstMonthReaching` | every balance, place, loan, credit and contribution; invariants 1 to 5 |
| `GoalOf`, `LimitReachedSince`, `FirstPastPeriodChange` | `EffectiveEnd`, pauses, the limit itself |
| the check of the entries being written | |

- A month-end state of a past month gets the same value: what is finished depends on the real today, not on the state's day.
- **The check** is made once, when the entry is written, for the command's own entries only, as `JournalWriter` does today. `LimitBreaches` therefore becomes a function of the entries to check and the rates. Replay does not judge old entries again.
- Checked are, as today, deposits, transfers and borrows into the bucket. A `Move` and a `Repayment` are not, although across currencies they can change the bucket's value: a loan that comes back and an exchange must never be blocked by a limit.
- **The value** is the amount in the limit's currency plus the other `NetContributed` amounts converted, **unrounded**. A plan in another currency gets the room converted and cut down to its minor unit. An amount of zero is not converted. With one currency everything is exactly as today, and no rate is asked for.

**Who loads them, and what it costs.** `LimitRatesLoader` in `Budget.Application`, for reads and commands. It asks only when a bucket with a limit has several currencies, in the state **before or after** the command: a limit, a currency or a plan that the command adds or removes counts. Then it makes one call of `GetKnownRatesAsync` (new in the provider, step 22), for the last day of each finished month since the first plan of such a bucket, today, and the entry's date.
- Normal case: two indexed reads of stored rates in the local database. A missing day costs one request to the source (at most 5 s), once; afterwards it is stored.
- While the source is down, each such request tries again, as the overview and the reports do today.
- *Reads:* overview, buckets, plans, plan periods, the plan reports, the allocation preview.
- *Commands:* only those that change or judge months (plans, pauses, waivers, limits, reversals of them, and archiving a bucket, which asks whether an ended plan still has something due) or put money into such a bucket. A spend asks for nothing.
- Loading never fails, so it cannot disturb a repeated command. `limit.rate_needed` is decided after the repeat check.

### Invariant 6 and "state comes from the journal"

Said openly, and written into the specification in step 1:

- How a finished month is judged (asked, shortfall) is now computed from the journal **and published reference data**. Balances, loans, credits and every amount of money still come from the journal alone.
- A finished month of a plan in a bucket with a limit and several currencies can change without an entry in two cases only: its official rate was missing and arrives (until then also when the owner types a newer rate for a day in it), or the source corrects a rate and the rate store is filled anew (a stored rate is never changed otherwise).
- **The guard `plan.past_period_changed` compares both sides with the same `LimitRates`,** so it never fires because of a rate, only because of the change that the owner makes.
- For a finished month whose room needs a rate before or after the command and has no final one ([E8](#e8)), the guard also compares what needs no rate: the limit in force on the month's first day and, for each plan that existed before the command, its own uncapped accrual and the uncapped accruals of the plans created before it (they take from the room first, and a new plan can be dated before an existing one). A month that needs no rate is compared as today. A difference there is a change. So a rate that arrives later cannot reveal a change that the guard let through.
- *Text to change:* ARCHITECTURE 2.3 ("State is derived by replay"), 3 (historical rates), 4.5 (a month accrues), 4.6, 7 (invariants 6 and 10), 13.4; rule 6 in CLAUDE.md. *New row in `docs/DECISIONS.md`,* which refines the rows "Invariant 6 is checked generically (B8)", "`LimitChanged` replaces `LimitRaised` ... (B12)" and "Reports replay once and keep the month ends (C6)".

### A typed rate

- **Stored in the entry, only when typed and used:** the optional element `rates: [{ from, to, rate }]`. Its day is the entry's date. Nothing else about rates is stored in the journal.
- Where the provider has the rate, a typed one is ignored and not stored.
- From then on it is a known rate of that day. It serves until an official rate exists: for the entry's check, for today while nothing newer is known, and for a finished month that has no official rate.
- `HasSameContent` ignores it, so a repeated command succeeds even when the provider has the rate by then.
- **Clearly wrong:** not above zero is `validation.failed`. More than 10 % away from the last known rate: the form warns and shows what the bucket would be worth, but does not block. If it is saved, no amount of money is wrong: it can let that one payment through or refuse it, and it disappears behind the official rate. Reversing the entry removes it.

### Which rates a command needs: one function

`LimitRateNeeds` answers it for the writer, for the form and for the preview, so they cannot differ. Input: the state, the date, and the movements (bucket, currency, kind). Output: per pair the rate, its date, its source (`Official`, `LastKnown`, `None`) and whether the movement is **checked** against the limit.

- It looks at every bucket with a limit that the command gives money to, a repayment's lender and a move's bucket included; at an investment bucket that pays (it can go below zero in a currency it never held); and at the bucket of a new plan or limit. The pairs are each currency that the bucket then holds or plans in, against the limit's currency.
- **What the form does:** `Official`: nothing. `LastKnown`, checked movement: the optional field "1 EUR = ? PLN" with "No official rate for 12 Jan 2027. Left empty, the last known one is used: 4.28 of 9 Jan 2027". `LastKnown`, not checked: nothing, because no rate is used. `None`: the field is required.
- **On the server:** a pair with `None` and no typed rate is `limit.rate_needed` (422, parameters `currencies` and `to`), and nothing is written.
- The form asks through `GetEntryRates` (`GET /v1/rates/for-entry?on=&movement=<kind>:<bucketId>:<currency>`, with `movement` repeated, one per movement), the allocation through `limitRates` in the preview's answer. That covers every line: the owner's, those added by automatic mode, a lender's, the paying investment bucket, and the bucket preselected for the remainder.
- If an official rate arrives between the question and saving, it is used. Nothing is saved with the last known rate, so there is nothing to correct and no message about it.

### What happens when the month changes

Limit 20,000.00 PLN, 5,000.00 EUR in the bucket since December, plan 500.00 PLN a month from January.

| Day | Rate | What the app shows |
|---|---|---|
| end of January, February, March | 4.00 each | worth 20,000.00 PLN: each of the three months asked 0.00 |
| 5 April | 3.80 | worth 19,000.00: **April asks 500.00.** January to March stay at 0.00, no shortfall |
| 10 April | 3.80 | the owner pays 500.00 PLN. Nothing is due |
| 20 April | 4.00 | April asks 0.00, so the 500.00 show as prepaid |
| 30 April | 3.85 | April asks 500.00 again and is paid. So it closes, and stays that way |
| 1 May | 4.00 | May: 20,500.00, asks 0.00 |
| 31 May | 3.80 | 19,500.00: May asks 500.00, not paid |
| 1 June | 3.80 | May closed as on its last day: **500.00 are a shortfall.** The owner pays or waives it |

- **A month closes with what the app showed on its last day.** During the month the figure can move with the rate; after it, it stands still. The only later change is a preliminary month that gets its official rate.
- If 31 May has no official rate yet, 1 June judges May with the last known one, say 4.00 of 28 May: it asked 0.00, marked as preliminary. When 3.80 arrives, 500.00 appear as a shortfall.
- Prepayment and carry-over need no rule of their own: the credit is fixed, and what the months ask for is settled oldest first, as today.
- A plan can ask for 500.00 PLN today while a payment dated last month is refused, because the bucket was full at that day's rate. The preview with that date says so ([E13](#e13)).

### Rejected

- **Rates saved with the entries** (the earlier draft of this plan): each entry kept a set of rates, and a finished month used the last one saved in it. Past months needed no reference data, but a month without an entry closed with an old rate: a shortfall of 500.00 could appear although the screen had shown 0.00 all month. It also needed a proof that a set always exists, and a field in most entry types. Rejected by the developer on 1 Jan 2027.
- **Today's rates for finished months too:** each of them would change every day.
- **Only the limit's own currency counts:** a bucket with EUR and a PLN limit would never be full.
- **Stored month-end figures:** a projection, and a job to write it (rule 6, rule 1).

A **limit raise** in a deposit or an allocation stays in the limit's currency.

<a id="e12"></a>
## E12. Converted figures, goals and a missing rate

- Every current figure uses **today's** rates, is computed on each read and never stored, and carries its rate date: a bucket's total in its display currency (`GetRateAsync`), and everything about a limit, which is the plans' current and future months, `limitReached`, the goal and the forecast ([E11](#e11)).
- A figure about a limit uses the last known rate, with its date, when today has none.
- For totals, all or nothing per figure: when one needed rate is missing, that figure is left out with `fx.rate_unavailable`; every amount in its own currency stays.
- **A currency whose amount is zero needs no rate** in any such figure. This fixes the difference between the overview and the allocation report that stage 2 left open.
- What the bucket's plans ask for (due and shortfall) is a list per plan currency, never converted. It never depends on the display currency.
- `requiredMonthly` and `forecastMonth` are in the limit's currency and count the bucket's other currencies and plans at today's rates.
- A plan's status `LimitReached` and the bucket's `limitReached` use the same rates. They still differ in what they look at, as today: the plan at the amounts at the end of last month, the bucket at the amounts now.

<a id="e13"></a>
## E13. Allocation across currencies

- *Decided:* one payment has one source account and the money stays there.
- The request names the account (`accountId`; from a bucket it is the place that pays). The payment's currency is the account's. Every line's `amount` is in it; the lines sum to the payment exactly (invariant 9). A line whose plan or loan is in another currency also carries `credit`.
- **Rates:** the preview takes the rate of the payment's date for each target currency, else the last known one ([E8](#e8)). The request may carry typed ones (`rates: [{ currency, rate }]`), which win **for credits and for the caps by a due or an outstanding principal only**. The answer returns those it used, with their date and source; the owner confirms the credits that follow from them.
- **The room under a limit never uses a typed conversion rate.** It uses the rate that the write will use ([E11](#e11)): the official one of the payment's date, else `typedRates`, else the last known one. For a payment of today these are today's rates, as in the plans' dues. Preview and write get the same `typedRates`. The answer lists in `limitRates` every pair that the write needs, for all lines, a lender, a paying investment bucket and the preselected remainder, from the same function as the writer. Where no rate is known and the owner types one for a credit, the form offers it for the limit too.
- **Caps in the payment's currency,** so the engine and its proof stay as they are:
  - plan due and outstanding principal: `due / rate`, rounded **up** to the minor unit. A line that takes the whole cap gets the whole due as its credit. Otherwise the credit is the amount at the rate, banker's rounding, at most the due. A loan is therefore never overpaid.
  - room under a limit: `room / rate` at the rates that the write uses, cut **down**.
  - a line whose credit would round to zero is proposed as zero.
- **Proportional repayment** (`loansOfBucketId`) works on the caps in the payment's currency; each share gets its credit by the same rule. Loans of one lender may have different currencies.
- **Automatic mode** considers every active bucket with a priority, whatever its currency. Order, ties and the 50 lines stay.
- **Without any known rate** a manual line comes back with proposal zero and the reason `fx.rate_unavailable`; automatic mode leaves the target out and lists it in `skipped`. The owner can type a rate and preview again. A limit without any rate: the preview answers `limit.rate_needed`, and the form asks for it ([E11](#e11)).
- **The preview looks at the same facts as the write.** `PreviewAllocation` gets an optional `occurredOn` (today when absent; `entry.date_in_future`):
  - the paying place: the least it holds from that day to today must cover the payment, else `bucket.insufficient_funds` with `accountId` (from step 12 for today, from step 28 for a past day; today's code looks at the whole bucket);
  - a loan's cap: its least outstanding principal from that day to today, zero before it was lent;
  - a limit's room: the limit in force on that day less the bucket's value at the end of that day, because the write checks each entry at its own position. A repayment line to the same bucket in another currency than its loan raises that value, so its effect is taken from the room first;
  - a plan's due stays the one of today: it is a proposal, not a hard rule.
  So a proposal that is confirmed with the same rates, before any other write and before the provider has a newer rate, is never refused. This is a property test of step 28.
- `AllocatePayment` checks only hard rules, as today: the sum, no target twice, a credit exactly when the currencies differ, each entry's own rules. `allocation.sum_mismatch` and `allocation.duplicate_line` stay.
- **More than 50 open loans of one lender:** nothing is built. Raising the limit would make one commit larger for a case that nobody has; the form already explains it.

<a id="e14"></a>
## E14. Reversals

- *Decided:* a reversal that would leave a savings bucket below zero in an account is refused and names the entry to reverse first; a whole allocation can be reversed in one action.
- **Naming the entry.** The first entry after which the place is below zero is always one that takes money out. `bucket.insufficient_funds` on a reversal gains `entryId` and `entryType` beside `date` and `accountId`. The Web app builds the sentence and a link to the Journal. No amount is a parameter.
- **`ReverseGroup`** (`POST /v1/journal/groups/{groupId}/reversal`): `newGroupId`, `occurredOn`, `note?`, and `lines [{ id, entryId }]`, one per entry of the group that is still effective.
  - The lines must be exactly those entries, else `entry.group_changed` (409): something was reversed since the screen loaded. An unknown group is `entry.not_found`.
  - All reversals are checked in one replay and written in one commit. `entry.has_dependents` counts only dependents **outside** the group.
  - Repeats as for every group (invariant 13).
- It works for every Budget group. The Journal offers it for allocations and for a deposit with a limit raise.
- **Known limit:** reversing a limit raise of an earlier month can change a past cap. Then the whole reversal is refused with `plan.past_period_changed` (invariant 6 wins over convenience). The owner reverses the payments one by one and sets the limit anew.

<a id="e15"></a>
## E15. Reconciliation per account; home accounts go

- *Decided:* compare, per account, what the buckets should have there with the recorded balance.
- `GetReconciliation` answers, per currency, one row per account: `held` (the sum of the buckets' places on the day), `buckets` (each with its amount), `balance` and its date, `difference = balance - held`, or the reason `reconciliation.balance_missing`.
- **Purpose stays** (daily spending is not entered): on a `Spending` account a positive difference is `unbudgeted`, a negative one is a difference.
- Totals per currency: the differences that are known, with the number of accounts without a balance. No difference across currencies.
- Counted: active accounts, and archived ones with money on the day. A past day is as known today, as now.
- **Proposed adjustment** per account: up goes to `Unallocated`. Down goes to `Unallocated` if it holds enough in that account, else to the only bucket that does, else none and the owner chooses. An archived bucket is never proposed.
- *Decided by the developer, 1 Jan 2027:* home accounts and account groups go completely.
- **One row can have many buckets, and one bucket can be in many rows.** The row's `held` is the sum over its buckets, and the difference belongs to the account, never to one bucket.
- **Home accounts are removed:** field, command, route, dialog, codes (`bucket.home_accounts_not_allowed`), groups and `ReconciliationParts`. `reconciliation.no_accounts` goes too: money is always in an account.
- **Preselecting an account** needs no stored setting. In this order: the only active account that fits; for money that leaves, the only place of the bucket with money; the account of the bucket's newest entry; otherwise empty. `GetBuckets` returns `lastAccountId` per bucket for this.

<a id="e16"></a>
## E16. Investment buckets until phase 3

- *Decided:* their entries name accounts too.
- They take opening balances, deposits, transfers and moves, as today plus moves. `Spend` and `Borrow` stay refused.
- Their places **may go below zero**, as `NetInvested` may today: a profit taken out is more than was put in. Invariant 1 stays about savings buckets.
- *Decided by the developer, 1 Jan 2027:* they count in reconciliation now.
- They **join reconciliation**, which ARCHITECTURE 4.8 left to phase 3: their money at the bank is part of the bank's balance. Without them each such account would show a false difference.
- Until phase 3, money sent to an exchange or a broker is a `Move` to an account of kind `Other` with that name. Recording a market value there would show as a difference; GETTING-STARTED says to record none. Phase 3 brings the real kinds.

<a id="e17"></a>
## E17. Reports, history and CSV

- **Monthly report, per currency:** change = income + opening balances - spends + adjustments up - adjustments down - lent outside + repaid from outside + exchanged in - exchanged out - fees.
  - *Exchanged* counts every two-sided entry whose currencies differ: `fromAmount - fee` out, `toAmount` in. *Fees* counts every fee.
  - Transfers between buckets in one currency are shown and cancel out. An exchange is never income (invariant 5).
- **The effect of rates is shown apart.** Converted change = effect of payments + effect of rates. Effect of rates = for each currency, the amount at the start times the change of its rate over the month; effect of payments = the rest. It is a gap when one of the two rates is missing.
- **Bucket history:** amounts per currency, and the total in the display currency at each month end's rate, with the same split. The range, "as known today" and gaps stay.
- **Net worth and allocation shares** stay converted as they are, per currency first. A share uses the bucket's total over its currencies.
- **Plan versus actual** is in the plan's currency. Payments in another currency are listed with the original (`paidAmount`, or the arriving amount) and the credit.
- **CSV:** every amount keeps its currency column. New columns go last: account, original amount and currency, credit, rate, fee.

<a id="e18"></a>
## E18. Screens and the first setup

- **Bucket card:** converted total with its rate date; below it one line per currency; the amounts per account on expanding. With one currency there is no second line.
- **Accounts tab:** each account shows its recorded balance and which buckets have money there.
- **Journal:** the account's name on each row, and an account filter in the address (`account=`), run in the database like the others.
- **Add entry:** the account is chosen first where it decides the currency, next to the amount. `Move` is a kind of its own, called "Move between accounts". A conversion shows both amounts, the rate and the fee. The summary step names buckets, accounts, both amounts and what it counts for.
- **First setup** (*decided:* settings, accounts, buckets, opening balances): the overview shows a checklist until the first entry exists. Each item links to its screen and is ticked from data, so nothing is stored. *Add entry* without an account shows the same hint instead of an empty form.
- *Decided by the developer, 1 Jan 2027:* `AddEntryPage` and `AllocatePage` are split in a step of their own (16), right before both change in one merge (17). **This changes the decision of 31 Dec 2026 in the record** ("split when they are next changed, not in a step of their own"). Step 16 also builds the shared account field.

<a id="e19"></a>
## E19. One shared write path

- *Decided:* one write path for all journals; each context keeps its rules; no stored data and no behaviour changes.
- **Where:** `FinTrack.Shared.Kernel/Ledger`, because Application projects reference the kernel and never `Shared.Infrastructure`, and the parts it needs (`ILedger`, `LedgerCommit`, `IClock`, `Result`) are there. No new package.
- **Shape:** `JournalWritePath<TEntry, TState>` runs the order once: shape of the IDs, load, today, draft, draft check, repeat check, rules, entries' own rules, the context's replay checks, one commit. A context gives it functions for loading, today, the draft and the replay checks. Entries implement a small interface (`Id`, `GroupId`, same content); a state offers its version, an entry by ID and the size of a group.
- `JournalWriter` and `AccountsJournalWriter` stay as thin fronts with their public methods, so no handler changes.
- *Rejected:* a base class (hides the order) and copying a third time.
- *Proof:* the existing tests of both writers pass unchanged, and a tiny invented ledger in `FinTrack.Shared.Tests` runs the path on its own.

<a id="e20"></a>
## E20. Forms return to where they were opened; messages

- *Decided:* where each form returns, the second button, 10 and 5 seconds, texts that say what was saved.
- **How a form knows its start:** a query value `from` in its address, such as `entries/new?kind=deposit&plan=...&from=plans`. It survives a reload and is passed on from *Add entry* to *Allocate*.
  - *Rejected:* memory in the app (lost on reload) and the browser's history (may lead outside, or to the form itself).
  - `ReturnAddress` accepts only a relative address whose first part is a known page of the app; anything else means Overview. So a crafted link cannot send the owner elsewhere.
  - The form is replaced in the browser's history, so *Back* does not reopen it.
- *Confirm and add another* keeps today's behaviour and `from`.
- **Texts** (amounts through `MoneyFormatter`; after step 25 with both amounts for a conversion):

| Saved | Text |
|---|---|
| Opening balance | Opening balance saved: 500.00 PLN in Car |
| Deposit; with a raise | Deposit saved: 500.00 PLN to Car; "... Limit raised to 2,000.00 PLN" |
| Spend | Spend saved: 500.00 PLN from Car |
| Transfer | Transfer saved: 500.00 PLN from Car to Holiday |
| Move (from step 17) | Move saved: 500.00 PLN from Bank to Cash |
| Borrow | Loan saved: 500.00 PLN from Car |
| Repayment | Repayment saved: 500.00 PLN to Car |
| Adjustment | Adjustment saved: +500.00 PLN in Car |
| Allocation | Allocation saved: 500.00 PLN in 3 lines |
| Balances | Balances saved: 2 accounts on 15 Jan 2026 |

- **One helper** for messages with a button sets 10 seconds and `RequireInteraction = false`. A guard test finds any other use of a snackbar action.

<a id="e21"></a>
## E21. The time zone and number format fields

- *Decided:* opening shows all options, typing filters.
- *Checked for this plan:* `SettingsForm.razor` sets no `Strict`; MudBlazor 9.17.0 documents `Strict` as `true` by default, "will trigger a SearchFunc with the current Text. Otherwise, an empty string is passed". That fits the reported cause. **It was not reproduced in a browser**, so step 7 first writes the failing browser test.

<a id="e22"></a>
## E22. The plan-step workflow

*Decided* in "Workflow" 1 to 4. *Settled:*

- `run-plan-step`: small work is not split into slices to save tokens; the Handover block is replaced after every slice and phase and works in the middle of a phase; hand over before a break of more than an hour; 150k tokens is a guide.
- The orchestrator only searches before the first delegation. Afterwards it reads what touches money rules, stored formats or an agent's doubt.
- **A smaller start:** unused skills go into `skillOverrides` (`"off"`) of the project's committed `.claude/settings.json`. Connectors cannot be set there: turning one off with `/mcp` writes `disabledMcpServers` for this project into the developer's own `~/.claude.json`, so that is the developer's action. (Found in step 2: `disableClaudeAiConnectors` in a settings file turns off all claude.ai connectors at once; the choice stays the developer's.) Measure the first context before and after; the list is agreed with the developer in the step.

<a id="e23"></a>
## E23. The agents

*Decided* in "Workflow" 6. *Settled:*

- **The name:** plans say `test-writer` until step 2, which renames the agent and changes the Agent fields of every pending stage 2c step in the same commit. `guidance-check.mjs` rejects a pending step that names an unknown agent, so the new name cannot be used earlier. From step 3 on the agent is `tester`.
- **The shared list** of what a new entry type touches: `.claude/rules/entry-types.md`, with a section each for Budget and Accounts, loaded by its `paths` for the journal folders and named by `ledger` and `code-reviewer`.
- **The check for names:** `guidance-check.mjs` looks at words in backticks in `.claude/agents/*.md` and `.claude/rules/*.md`. A path must exist (placeholders such as `<Area>` and `*` are matched as patterns). A name in PascalCase must occur in a tracked `.cs`, `.razor` or `.csproj` file, or in a short list of exceptions in the script. Both kinds have a failing and a passing case in `test-guidance.mjs`.

<a id="e24"></a>
## E24. `verify.ps1` and the cost record

*Decided* in "Workflow" 3 and 5. *Settled:*

- The self-test runs when a file other than Markdown changed under `.claude/`, or a tested script in `scripts/dev`. It must not run for Markdown only, and must run for a changed hook, setting or skill script.
- `sonar-check.ps1` builds Debug. Its exit code 2 already fails the run; the step proves with a planted Debug-only compile error that this happens and that the error is shown. Two gaps are closed first: its build does not treat warnings as errors and skips results that are not Sonar rules, so it must fail on those too; and it builds nothing when no C# or Razor file changed, so `verify.ps1` then keeps its own Debug build.
- Costs: a price table with a date in `token-usage.mjs`, per model and kind of token, cache writes included. A model without a price is reported as unknown, never as zero.

<a id="e25"></a>
## E25. CI

*Decided* in "Workflow" 7. *Settled:*

- A new job **Repository checks** in `ci.yml` runs the hook self-test and `hygiene.mjs`; the guidance check stays in *Build and test*. `hygiene.mjs` needs the history (`fetch-depth: 0`) and compares with the merge base, or with the previous commit on `main`.
- The end-to-end job moves from `scheduled.yml` to `ci.yml`. The full run on `main` replaces the weekly one. *Decided by the developer, 1 Jan 2027:* no weekly run stays beside it, and it is accepted that a failure on `main` shows only as a red run, without an issue.
- `cooldown: default-days: 7` for all three ecosystems. Checked in GitHub's documentation on 31 Dec 2026: NuGet, GitHub Actions and Docker Compose support `default-days`, and security updates are not affected.
- **The developer's actions in GitHub** (or with their approval): after merging step 5, add *Repository checks* to the required checks and switch on "require actions to be pinned to a full-length commit SHA". *End-to-end tests* becomes required only after a stage without false alarms (decided in step 33, or later).

<a id="e26"></a>
## E26. Recorded for later phases, not built

Step 1 writes these into ARCHITECTURE 5.5, 8 and 13 and `docs/DECISIONS.md`:

- **Phase 3 plan:** what happens when linked ledgers disagree (a reversed deposit whose money was spent on crypto); a type of its own for asset quantities; the first real use of the outbox; no separate Investments agent for now; whether a message centre makes sense. Time-weighted return, XIRR and drawdown move into phase 3.
- **End of phase 4:** benchmark, risk and concentration, rebalancing hints.
- **Phase 5:** measure replay again; the message centre for import drafts. Imported balances are compared with the places of this stage. C25 stage 3 is done here, so 5a loses the per-account link.
- **Between 5 and 6:** closed months, reports as known on a date, the tax report.
- **After phase 6:** whether to serve other users. Nothing is built for it before.

<a id="e27"></a>
## E27. What stage 2 left open

| Item | Where |
|---|---|
| Donut tooltip cut off at 1280 px; month labels overlap at 360 px | step 9 |
| Focus after a refused save; focus test for "Resume all" | step 9 |
| A missing rate of a currency that holds nothing | step 21 ([E12](#e12)) |
| More than 50 open loans in "Repay all" | not built ([E13](#e13)) |
| Browser tests of step 32d that were only read; a run across midnight | step 31 |
| "Tests on the newest MongoDB" of 4 Jan 2027 | step 6 |
| The developer's own checks (phone, screen reader, Excel, scheduled backup) | after step 33; they hold up nothing |

<a id="e28"></a>
## E28. No new package

Nothing here needs a library. The weekly restore test installs the MongoDB Database Tools (Apache-2.0) on the CI runner only; the local script already needs them, and they are no dependency of the app.

## Contradictions found, and how the plan resolves them

| Text today | Need | Resolution | Update |
|---|---|---|---|
| 2.6: a removed or renamed property is a `V2`; 2.2: a new shape needs an upcaster | the redesign renames and removes | one recorded exception on an empty database ([E2](#e2)) | 2.2, 2.6 |
| 2.2 and 14: the C23 tool stays until phase 6 | its target format goes | removed in step 10b ([E3](#e3)) | 2.2, 2.3, 7, 14; CLAUDE.md rules 5 and 9 |
| 3 and 4.1: a bucket has one currency; one `Unallocated` per currency | several currencies | [E7](#e7) | 3, 4.1; "Each bucket has its own currency" in CLAUDE.md |
| 4.8: entries name no account; groups of home accounts; no investment buckets | the account on every entry | [E5](#e5), [E15](#e15), [E16](#e16) | 4.2, 4.8, 14.4 |
| 4.4: loans in one currency only | repayment in another | [E10](#e10) | 4.4 |
| 7, invariant 1: per bucket | per bucket and account | [E4](#e4) | 7 |
| record: a deposit names **one** account, but may be "converted and placed" | the paid amount would be lost | `paidAmount` ([E9](#e9)) | 4.2 |
| record: without a rate from the provider, amounts are typed; a limit over several currencies needs a rate at each write | refusing would block a move whose amounts are known | the form asks, but may be left empty: then the last known rate counts; only without one is a rate needed ([E11](#e11)) | 4.6 |
| invariants 6 and 10, rule 6: a past month never changes, state comes from the journal alone | a plan must ask again when a rate falls, and a finished month is judged by the official rate of its last day | amounts still come from the journal alone; how a plan's month is judged also takes published rates, as a parameter ([E11](#e11)) | 2.3, 4.5, 4.6, 7; rule 6 in CLAUDE.md |
| 13.4: a missing rate is a gap, never another day's rate | a plan's month needs an answer | reports keep the gap; a plan's month uses the last known rate and is marked as preliminary ([E11](#e11)) | 3, 13.4 |
| record: reverse a whole allocation, all or nothing; invariant 6 forbids changing a past cap | an old raise can block it | refused, with the reason ([E14](#e14)) | 4.2 |
| record: the two large pages are split when they are next changed, not in a step of their own | both forms must get accounts in one merge; with the split that is too much for one step | changed by the developer on 1 Jan 2027: step 16 splits them ([E18](#e18)) | a line in `before-phase-3.md` (step 1) |
| record: `tester` from this stage; `guidance-check` knows only existing agents | a plan written now cannot use the name | step 2 renames the pending steps ([E23](#e23)) | none |

## Packages

No new package ([E28](#e28)).
