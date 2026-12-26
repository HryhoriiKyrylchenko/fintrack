# Test audits: after phase 1a (19 Nov 2026), in phase 1b (step 19, 5 Dec 2026) and in phase 2 (step 32, 26 Dec 2026)

Between phase 1a and the 1b plan: are the tests reliable (no flaky tests), and do they check real behaviour (no tests that pass whatever the code does)? Branch `stage-1b/00-test-audit`, starting from `main` at `c9a5634` (1387 tests). Mutation testing first covered only the two Budget projects with 1a's rules; a second round (branch `stage-1b/00-test-audit-shared`, from `b0b6a1b`) added Stage 0's kernel and both Infrastructure projects, see [Second round](#second-round-stage-0-code-and-infrastructure). Phase 1b's code went through the same audit in plan 1b step 19, with the replay timing: see [Phase 1b round](#phase-1b-round-plan-1b-step-19-5-dec-2026).

## Result

- **No flaky test found.** The whole suite ran 20 times in a row (Release, MongoDB): 27,740 test executions, 0 failures. Of 71 CI runs before the audit, 4 failed, none at random: a real race in the state loader (plan 1a step 7, fixed in the product), a test tied to one ICU version's culture data (step 13, fixed), a deliberate check that CI blocks merging, and one Stage 0 run.
- **Two tests that proved little, and the gaps listed below in what the tests check,** found by mutation testing and closed with 53 new test cases (1440 tests now, one explicit test skipped). One gap was a rule nobody had tested: reversing a transfer whose *other* side is an archived bucket.
- **Mutation scores** (Stryker.NET 5.1.0; share of tested mutants the tests notice):

  | Project | Before | After | Survivors after |
  |---|---|---|---|
  | Budget.Domain | 84.0 % (36 survived, 14 not covered) | **98.9 %** | 3, all equivalent |
  | Budget.Application | 74.6 % (60 survived, 22 not covered) | **97.5 %** | 7: 6 equivalent, 1 covered by the MongoDB integration tests |

  The "before" runs still counted argument guards, `ConfigureAwait` and exception messages; the "after" runs skip them (see `stryker-config.json`), so the gain comes partly from that and partly from the new tests.

## Method

1. **Flakiness, measured:** 20 consecutive runs of the whole suite, every failure logged by name.
2. **Flakiness, by pattern:** every use of the real clock in tests (dates of "yesterday" in `Etc/UTC`, unique database names, the clock's own test: all safe by construction), delays and time-outs (the 30 s delay in the rate provider's test is cancelled by the client's time-out), the order of version 7 IDs created in one millisecond (tests that depend on it space their IDs explicitly), shared state in CsCheck properties, which run samples in parallel (the model test locks its one shared set; nothing else is shared).
3. **Tests without real checks:** every test method (777, 1388 cases at the start) has at least one assertion; a scan flagged 15 whose assertions look like only success or "not empty". Most of them either check a value as well or test what is *allowed* (a valid time zone, a backdated entry), where success is the claim; two would pass even if the behaviour were wrong and were strengthened (an investment bucket's deposit is now checked to land in that bucket; filtering by an archived bucket now checks its entries are returned).
4. **Mutation testing** with Stryker.NET on the pure layers, where the money rules live: it changes the code in small ways (`>` to `>=`, a removed line, `All` to `Any`) and reports every change no test notices. Each survivor was classified as a missing test or an equivalent change.

## Gaps found and closed

| Where | What a broken version did that no test noticed | New test |
|---|---|---|
| `BudgetState` (`BucketBalance.Available`) | `NetContributed + OutstandingPrincipal` instead of `−`: the principal is always 0 until loans (phase 1b), so invariant 2's formula was unpinned exactly where 1b needs it | `Available_IsNetContributed_LessOutstandingPrincipal` (ARCHITECTURE 4.3's example) |
| `ReverseEntry` | `All` instead of `Any` for "touches an archived bucket": a transfer with one archived side could be reversed, putting money back into an archived bucket | `ReversingATransfer_ThatTouchesAnArchivedBucket_OnEitherSide_IsRejected` |
| `AddTransfer`, `ReverseEntry` validators | without their note, tag and amount rules: an invalid note would reach the domain and end as a server error instead of a field message | `EntryValidatorTests` (deposit, transfer and reversal alike) |
| `EntryRules` | ten tags refused (`<` instead of `<=`) | 10 valid, 11 too many |
| Every handler | ignoring a failed state read: a crash instead of `concurrency.conflict` | `StateKeepsChangingTests` (all ten handlers; each also writes nothing) |
| `EntryInfo` | `All` changed to `Any` for tags; a missing source; a 30-character tag refused | three domain tests |
| `Bucket.Rename`, `BucketId`, `JournalEntryId` | an invalid name, or an empty ID, accepted | domain tests |
| `ReplayPosition` | its `<`, `>`, `<=`, `>=` operators had no domain test (the journal cursor relies on them) | `ReplayPositionTests` |
| `GetJournalValidator`, `JournalCursor` | a period with only an end refused; a cursor with an impossible day or instant accepted; the earliest instant refused | validator and cursor tests |
| `CreateBucketValidator`, `GetBucketsHandler` | currency, kind or profile rules missing; buckets created in one instant listed in the store's order | validator test; same-instant order by ID |
| `AddTransfer` | a transfer to an unknown destination (the branch had no test at all) | `UnknownDestination_IsNotFound` |

## Survivors accepted, and why

- **Equivalent** (no test can tell them apart, because the program behaves the same): an early `return 0` for the same entry that the comparison returns anyway; `break` in a loop over unique bucket IDs; `FirstOrDefault … ?? throw` against `First` (both an `InvalidOperationException` for a bug); the cached replay of `BudgetSnapshot.State` computed again (speed only); `??=` against `=` for the missing-rate reason (every reason is `fx.rate_unavailable`); `<=` against `<` when two rate dates are equal; the two sides of `??` swapped where only one can be set (`JournalWriter`); a reordered decode check in `JournalCursor` already guaranteed by the exact-length and alphabet checks before it.
- **Covered elsewhere:** the ledger name `"budget"` is pinned by the MongoDB integration tests, which Stryker does not run for Application.
- **Skipped by configuration** (`stryker-config.json`): argument guards (`ThrowIfNull`, `ThrowIfNegativeOrZero`), `ConfigureAwait` (the Functions host has no synchronisation context) and the messages of exceptions, which only describe programming errors. String mutations stay on, because in production code strings are resource keys and error codes.

## Second round: Stage 0 code and Infrastructure

The first round left out `Shared.Kernel` (money, currencies, the strict JSON contract, IDs: the most money-critical code), `Shared.Infrastructure` (storage format, ledger, outbox) and `Budget.Infrastructure`. The first report called the MongoDB projects not feasible, which was wrong: Stryker runs their integration tests against the local server (about 10 minutes each). The gaps below were closed with 26 new test cases (1466 tests now, one explicit test skipped).

| Project | Before | After | Survivors after |
|---|---|---|---|
| Shared.Kernel | 87.9 % (25 survived) | **91.8 %** | 17: 10 equivalent, 7 in setup that runs once per process (below) |
| Shared.Infrastructure | 84.4 % (39 survived, 34 not covered, 95 time-outs) | **80.2 %** (22 time-outs) | 61: 36 in setup that runs once per process, 9 log messages, the rest equivalent or accepted (below) |
| Budget.Infrastructure | 18.9 % (136 survived) | not run again | almost all in setup that runs once per process; sampled by hand (below) |

**Raw scores with MongoDB depend on the run.** The first two runs of Shared.Infrastructure on nearly the same code differed by 8 points: Stryker counts a mutant whose tests time out as killed, and the number of time-outs against the database varied (95, then 18). The gaps above come from reading every survivor of both runs and checking the doubtful ones by hand, not from the score.

**Setup that runs once per process shows as surviving.** Stryker builds every mutant into one assembly and switches mutants on while the tests run, in a test process that has already done its one-time setup: the BSON class maps (`registered = true`), the serializers and conventions, `FinTrackJson.Options`, the static `Currency` instances, the stored replay sort. A mutant there is never active when it matters, so it survives whatever the tests check. These survivors were checked by hand instead, each mutation applied to the source and the suite run:

- killed: an element name (`"ownerId"` emptied, 22 tests fail), the entry type name `"Deposit"` (4), the constructor lookup flags (87), the extra-elements convention (2), the decimal serializer (3), the Guid byte order (8), `"recordedAt"` dropped from the replay sort (1), the trailing-comma, duplicate-property and nullable JSON options (1 each), the `EUR` code (72), a validator left unregistered (2 Api tests);
- equivalent: `SetIsRequired` on a member set through the private constructor (the constructor mapping already rejects a missing argument), `SetIsRequired(true)` on an optional member (its default value wins), `SetIsRootClass` (the scalar `type` discriminator does not depend on it), `MakeReadOnly` on the JSON options (System.Text.Json locks them on first use).

### Gaps found and closed

| Where | What a broken version did that no test noticed | New test |
|---|---|---|
| `Money.Split` | each part as `Amount / weight / total`: with two parts the first part takes the rest, so both existing cases still passed | three unequal weights (20, 40, 40) |
| `Money` comparisons | `<` as `<=`, `>` as `>=`, `>=` as `>`: no test compared equal amounts | equal amounts with different scales |
| `UtcInstantJsonConverter` | an empty string read past its end (a crash instead of a rejection) | `""` is rejected |
| `LedgerName`, `Currency` | the shortest ledger name and the longest currency code refused | boundary cases |
| `CurrencyMismatchException` | a message without the currencies | the message names both |
| `RetryOnConflictBehavior` | `All` as `Any`: a conflict together with another failure was retried | not retried |
| `ValidationBehavior` | a rule on the whole message (empty property name) crashed | its field is empty |
| `MutableCollection.DeleteAsync` | a version below 1 accepted | throws, like `ReplaceAsync` |
| `MongoOptionsValidator` | a 63-character database name refused; a forbidden character at the start or a control character accepted; the messages emptied | boundary cases and the exact messages |
| `OutboxDispatcher` | a failed read of the outbox right after a commit thrown to the caller (the commit has already succeeded; the sweep delivers later): the branch had no test | dispatch against an unreachable server returns and logs |
| `OutboxDispatcher` | `&` as `\|` in the dispatch filter (other pending messages and already dispatched ones delivered too) and in the bookkeeping filter (another message of the same owner marked as dispatched): no test had two messages pending | dispatching one of two pending messages; dispatching an event twice |
| `OutboxDispatcher` sweep | `&=` as `\|=` in its paging: a failing message came back on every later page (more than once per sweep; with a page of failures, without end) | one failing message among more than a batch, tried once |
| `MongoLedger` | without its registration check, a commit to an unknown ledger created that ledger's collections on the fly, without indexes | throws and creates nothing |
| `LedgerDocuments`, `LedgerIndexInitializer` | ledger `testledger` accepting `testledger2_journal`; the sweep's `pending` index unnamed; collections created only where an index is (the existing check passed because earlier tests had created the collection) | boundary name; the outbox index; a fresh ledger's collections |
| `EntrySourceSerializer` | a stored source that is not a string: no test | rejected on read |

A test for `EventNameAttribute` on a derived type was added as well. Its mutant (`inherit: true`) is equivalent, because the attribute is also declared `Inherited = false`, but the rule (each stored event type names itself) is now pinned.

**Equivalent survivors in this round:** a removed `throw` where the next line rejects the value anyway (the JSON converters for a wrong token type; a GUID in the wrong format becomes `Guid.Empty`, which is rejected; the BSON serializers, whose errors the driver wraps in a `FormatException` in any case); `>>` as `>>>` on a byte (always positive); `ValidateOptionsResult.Fail` with no failures (the options factory throws only for messages); log messages; the `validators.Length == 0` shortcut (same result without it); the ledger's own owner check, which the collections repeat (defence in depth: both owner tests still throw and write nothing); `SingleOrDefault` as `FirstOrDefault` for the ledger head (one per owner by a unique index).

**Not covered by these test projects, covered elsewhere or accepted:** the FX options validation and `GetHealth` are tested by the Api integration tests; `LedgerCollections.Find` differs only when a type and its base type are both mapped, which no ledger does; a handler that fails with an error that is not an `AppError` (the convention forbids it); the defaults of `MongoOptions` (any default fails validation at start); concurrency races (an index created twice at once, a duplicate key between two rate writers) and a failed outbox bookkeeping write would need fault injection in MongoDB; a misconfigured owner context is a bug guard.

## Phase 1b round (plan 1b step 19, 5 Dec 2026)

Branch `stage-1b/19-mutation-and-replay-speed`, from `main` at `5d297c0` (2985 tests). Phase 1b (steps 3 to 17) added loans, adjustments, `YearMonth`, plans with versions, pauses and waivers, limits, repayment plans, the read contracts and the allocation engine to the three Budget projects; each step had run 3 to 12 hand mutations, but none of it had been through Stryker. Same tool (Stryker.NET 5.1.0, `mutation-level` Standard, `stryker-config.json` unchanged), every file of each project; Domain with its unit tests, Application with its tests including the model test at its default sample count, Infrastructure with its integration tests against the local MongoDB.

| Project | First run | After | Survivors after |
|---|---|---|---|
| Budget.Domain | 95.1 % (39 survived, 2 not covered, 2 time-outs) | **96.2 %** | 32, all equivalent |
| Budget.Application | 91.6 % (69 survived, 1 not covered, 1 time-out) | **98.3 %** | 14: 13 equivalent, 1 in setup that runs once per process (killed by hand) |
| Budget.Infrastructure | 11.7 % (250 survived) | 11.7 % (no Infrastructure test changed) | 250, all in setup that runs once per process (222 class maps, 23 registrations, 5 static sort and serializer); a sample of 41 applied by hand, below |

The gaps below were closed with 103 new test cases (10 in Budget.Domain, 93 in Budget.Application, most of them rows of table-driven theories): 2985 tests before, 3090 now, of which 3 are explicit and skipped (the Frankfurter test and the two timing tests). No production code changed: no survivor revealed a bug.

### Gaps found and closed

| Where | What a broken version did that no test noticed | New test |
|---|---|---|
| The 1b commands' validators (`AddBorrow`, `AddRepayment`, `SetRepaymentPlan`, `CreatePlan`, `ChangePlanAmount`, `PausePlan`, `ChangePlanPause`, `SetPlanEnd`, `WaiveShortfall`, `AllocatePayment`) | without their note, tags or tag rule, their required amount, plan ID or pause mode: invalid input would reach the domain (the same gap 1a closed for its commands) | `EntryValidatorTests`, table-driven over every command; a borrow to a bucket and to `Unallocated` at once |
| `AllocatePayment` and `PreviewAllocation` validators | a line without an amount or with an empty plan, loan or bucket ID accepted; 50 lines (the maximum) refused; a missing line next to a real one crashed; a source of a bucket only, or of `Unallocated` only, refused; a raise refused for a different bucket, or after a line of the same bucket that raises nothing | `AllocationValidatorTests` (six tests) |
| `AllocationRules` | two lines for two different plans, or two different loans, refused as a duplicate (the target key emptied); one line of zero among positive ones previewed; a loan line in another currency than the loan accepted (before, only the random model test noticed) | `PreviewAllocationHandlerTests`, `AllocatePaymentHandlerTests` |
| `EntryDependencies` (B5) | a plan's own end change or linked transfer not counted as a dependent, or another plan's counted; a pause with no change counted as having one | `ReverseAndArchiveHandlerTests` (a plan's six kinds of dependent; a pause) |
| `JournalWriter` | a limit broken on two dates by one command reported with the later date; the guards for no entry and for a repeated entry ID removed (another `ArgumentException` hid them); a draft whose second entry has another ID accepted | `JournalWriterGroupTests` |
| `PlanSchedule`, `RepaymentSchedule` | the last month a `YearMonth` can hold (9999-12) crashed the standing, the period table and the expected figure (the `break` before `Next()` untested) | one test each |
| `BudgetState.FirstPastPeriodChange` (invariant 6) | with two plans, the earliest changed month of the second one missed when the first changes later | `PastPeriodTests` |
| `BudgetState` (pauses) | a change of one of a plan's two pauses applied to both, or lost | `PauseAndWaiverStateTests` |
| `Repayment` | a repayment of exactly zero accepted (only a negative amount was tested) | `BorrowAndRepaymentTests.Repayment_OfZero_Fails` |
| `ReplayOrder`, `LoanId`, `PlanId` | two missing entries not compared as equal; an empty loan or plan ID accepted | domain tests |

### Survivors accepted, and why

- **Equivalent, Domain (32):** a boundary where both arms give the same value (`<` against `<=`, `>` against `>=` on equal months or amounts: 17 in `PlanSchedule`, `RepaymentSchedule`, `PlanCap` and `BudgetState`); a `break` whose loop ends anyway or whose later months cannot change the result (`RepaymentSchedule.Overdue`, `PlanSchedule.FirstPastPeriodChange`, unique bucket IDs); five `??=` caches of derived values recomputed on every call (speed only); plan entries recorded for every deposit and transfer, which `BuildPlans` skips when they name no plan; `FirstOrDefault ... ?? throw` against `First`; the two sides of `??` swapped where only one can be set; a `NetContributed` point added with the unchanged value (the step function it feeds is the same). Each was argued by reading, then applied by hand with the whole Domain suite green.
- **Equivalent, Application (13):** the same kinds (equal boundaries, `FirstOrDefault` against `First` before a `throw`, a `??` whose sides cannot both be set); an unreachable `throw` arm in `AllocatePayment`; the invariant-6 baseline replayed when it is already cached, or computed when no definition entry is written (same state); a reordered `JournalCursor` decode check (as in 1a); `??=` for the missing-rate reason and the empty message of a validation failure (`ValidationBehavior` reads only the property and the code). Each applied by hand with the Application suite green.
- **One-time setup:** the ledger name `"budget"` (a `static readonly`): applied by hand, 8 Application tests fail.

**The Infrastructure sample**, each applied to the source with `FinTrack.Budget.Infrastructure.IntegrationTests` run (and the Api tests for registrations): killed: the stable `type` name of each of the 11 entry types added in 1b (3 to 6 tests each); one element name of each, including the `YearMonth` elements `validFrom` and `from` (2 to 4 each); `groupId` renamed or made required; the optional elements of 1b (`planId`, `validTo`, `to`, `limit`, `toBucketId`, `fromBucketId`) made required or renamed; `"occurredOn"` emptied in the journal sort; `JournalWriter`, `BucketEntryWriter` and `IEntryDependencies` left unregistered (Infrastructure tests); `AddBorrowValidator`, `AllocatePaymentValidator` and `PreviewAllocationValidator` left unregistered (only the Api tests notice: the Infrastructure tests call handlers without the pipeline). Equivalent: the `EntrySourceSerializer` `throw` (as in the second round; 186 green).

**Stryker's figures needed checking in both directions.** Two mutants changed class between the runs: one (a repayment of zero) counted as killed in the first run survived every Domain test when applied by hand, and one (the loan line's currency) was killed in the first run only by the random model test. Both were closed with plain tests. A third run of Application on an unchanged checkout took 17 minutes instead of 5 and counted 294 time-outs (99.8 %): the machine was slow during that run, and Stryker counts a test that runs past its limit as a kill. The table gives the next run (2 time-outs). With the MTP runner in preview, the per-test coverage Stryker captures, and so which tests it runs for a mutant, is not fully reliable: the survivors and the doubtful kills are read, not the score.

### Replay speed (rule 6)

Measured with the explicit tests `ReplaySpeedTests` (`FinTrack.Budget.Infrastructure.IntegrationTests/Performance`): a history written through the real handlers, with a fake clock moved forward month by month so that every command is accepted (invariant 6 included), on a fixed random seed; then, with the clock at the last month, each call timed with a `Stopwatch`: the first call, five warm-up calls, 20 timed calls. The handlers are called directly, as in the other integration tests, so the Api pipeline (validation, retry on conflict) is not included. Machine: Windows 11 (10.0.26300), 16 logical cores, .NET 10.0.15, Release build, MongoDB 9.0.8 local single-node replica set.

| Size | Entries | Commands written | Generation |
|---|---|---|---|
| Realistic: 5 years, about 30 entries a month, 8 user buckets (PLN and EUR), 6 plans, a loan a year | 1,796: Spend 960, Deposit 433, Transfer 180, Reversal 60, Repayment 54, PlanAmountChanged 53, Adjustment 19, PlanCreated 6, Borrow 5, PlanPaused 5, RepaymentPlanChanged 5, ShortfallWaived 5, LimitChanged 4, OpeningBalance 3, PlanEndChanged 2, PlanPauseChanged 2 | 1,473 | 33.7 s; a command took 17.5 ms in the first month, 33.2 ms in the last |
| Large: 10 years with the day-to-day entries (spends, deposits, transfers, reversals) doubled, about 51 a month; plans, the salary, loans and adjustments as in the realistic size | 6,156: Spend 3,720, Deposit 1,175, Transfer 720, Reversal 240, Repayment 109, PlanAmountChanged 93, Adjustment 39, Borrow 10, PlanPaused 10, RepaymentPlanChanged 10, ShortfallWaived 10, PlanCreated 6, LimitChanged 5, PlanPauseChanged 4, OpeningBalance 3, PlanEndChanged 2 | 5,431 | 259.3 s; 22.1 ms per command in the first month, 78.5 ms in the last (per command, the month's allocation preview included; the first month also includes setup) |

Milliseconds; "cold" is the first call after the generation (the code paths are already partly compiled, so it is indicative only).

| Realistic size | Cold | Min | Median | 95th pct. | Max |
|---|---|---|---|---|---|
| `GetBudgetOverview` (loader, replay, mapping) | 55.0 | 18.2 | **23.3** | 29.8 | 29.9 |
| `AddDeposit` (loader, replay, commit) | 41.2 | 26.5 | **31.6** | 35.5 | 36.6 |
| `BudgetStateLoader.LoadAsync` (MongoDB reads) | 24.1 | 14.6 | 18.5 | 24.8 | 25.9 |
| `BudgetState.Replay` (memory only) | 2.1 | 1.4 | 1.5 | 2.7 | 3.3 |

| Large size | Cold | Min | Median | 95th pct. | Max |
|---|---|---|---|---|---|
| `GetBudgetOverview` | 107.0 | 59.5 | **69.9** | 83.2 | 90.2 |
| `AddDeposit` | 104.3 | 66.8 | **79.3** | 95.2 | 100.3 |
| `BudgetStateLoader.LoadAsync` | 46.0 | 46.2 | 54.4 | 60.4 | 62.0 |
| `BudgetState.Replay` | 6.2 | 5.6 | 8.0 | 9.6 | 17.3 |

An earlier run of the same generated journals (the seed is fixed) gave medians of 30.1 and 36.2 ms (realistic) and 74.4 and 83.2 ms (large): the figures vary by some milliseconds between runs.

**Result:** the warm median of the overview and of one command stays far below the 200 ms the plan assumed, also at the large size. The replay itself is a small part; most of the time is reading the journal from MongoDB, and the commit. **No stored projection is proposed** (rule 6 unchanged). A command's cost grows with the journal, since each one reads and replays all of it; that is what a projection would remove. Extrapolated linearly (about 11 ms per thousand entries), one owner reaches 200 ms at roughly 17,000 entries (one command) to 18,000 (the overview), close to 50 years at the realistic rate. Not measured: the Functions host and HTTP around a call, a cold start of the host, MongoDB Atlas over a network (phase 6), and a slower machine.

**Month ends (plan 2 step 6, C6):** `ReplaySpeedTests` also times `BudgetState.ReplayMonthEnds` over every month from the first entry's through today's (about 60 points at the realistic size, about 120 at the large), memory only. Two runs on the same machine, Release, the same seed; medians in ms:

| Run | Realistic `Replay` | Realistic `ReplayMonthEnds` | Large `Replay` | Large `ReplayMonthEnds` | Realistic / large `GetBudgetOverview` |
|---|---|---|---|---|---|
| 1 (a review agent reading files at the same time) | 1.5 | 1.5 | 8.9 | 9.6 | 23.9 / 104.0 |
| 2 (idle) | 2.1 | 2.2 | 10.5 | 11.2 | 30.0 / 76.3 |

Keeping every month end costs about the same as one replay, as C6 assumed. The overview's large-size median varied by about 30 ms between the two runs while its loader and replay did not; the step changes nothing on that path but the plans' dated contributions, so this is read as machine noise (compare the earlier 69.9 and 74.4). Not timed: reading `Plans` on every checkpoint (each checkpoint builds its own, lazily); step 15 times what it reads.

## Phase 2 round (plan 2 step 32, 26 Dec 2026)

Branch `stage-2/32-mutation-testing`, from `main` at `4753197` (5231 tests). Stage 2 added the Accounts context (three projects, first time under Stryker), goals, automatic allocation, proportional repayment, the reports, reconciliation and the FX code of step 31b. Same tool and configuration as in 1b (Stryker.NET, MTP runner, `stryker-config.json` unchanged), eight projects; the migration tool is left out (one-time, proven by its own run and tests).

| Project | Score | Survived | No coverage | Run |
|---|---|---|---|---|
| Shared.Kernel | 88.7 % | 20 | 22 | 1.5 min |
| Budget.Domain | 96.6 % | 34 | 3 | 10.5 min |
| Budget.Application | 98.7 % | 16 | 2 | 21 min |
| Accounts.Domain | 93.8 % | 7 | 0 | 1 min |
| Accounts.Application | 95.9 % | 4 | 4 | 2 min |
| Shared.Infrastructure | 88.0 % | 52 | 37 | 19 min |
| Budget.Infrastructure | 84.9 % | 60 | 1 | 4.5 min |
| Accounts.Infrastructure | 84.8 % | 16 | 0 | 2 min |

How the candidates were checked (corrected on 26 Dec 2026: this paragraph first said that every one was applied by hand):

- **Applied to the source,** with the owning test project run: most mutants behind the gaps below, and of the equivalent ones the JSON converters, the BSON serializers, `FinTrackJson` 83, `AllocationPlanner` 106, `PlanSchedule` 175-176 and 573, `BudgetState` 288, `LedgerCollections` 60, `MongoLedger` 213, `FrankfurterFxRateProvider` 291 and `MongoAccountsStore` 18. Many were applied several at once, so which test catches which mutant is partly reasoned.
- **Only read,** about 50: the other equivalent mutants of Budget.Domain and Budget.Application, `FinTrackJson` 82, `ValidationBehavior` 35, `GetHealth` 40-48, `MongoOptionsValidator` 36, `EntrySourceSerializer` 17-19, the races below, and, among the gaps with a new test, `Goal` 30, `ReplayOrder` 24, 34, 35 and 43, and `ReplayPosition` 15, 24, 25, 37 and 43.

Stryker was not run again after the new tests, so there is no "after" score. 59 new test cases close the gaps below (5231 tests before, 5290 now, 3 explicit and skipped; Shared.Tests 18, Accounts.Domain 9, Accounts.Application 14, Budget.Domain 3, Budget.Application 7, Shared.Infrastructure 7, Accounts.Infrastructure 1). **No production code changed: no survivor revealed a bug.**

### Gaps found and closed

| Where | What a broken version did that no test noticed | New test |
|---|---|---|
| `ReplayPosition`, `ReplayOrder`, `JournalEntryId` (kernel since stage 2) | not covered by the kernel's own tests at all (only by Budget.Domain's, which Stryker does not run for the kernel): the order operators, the byte comparison of IDs, an empty entry ID | `FinTrack.Shared.Tests/Journal/ReplayOrderTests`, `JournalEntryIdTests` (with CsCheck properties) |
| `AccountsJournalWriter` | its guards (no entry, a repeated ID, several entries without a group, a draft that does not match) and the reuse of a stored group; the Budget writer had these tests since 1b | `AccountsJournalWriterGroupTests` (12) |
| `Account`, `AccountId`, `AccountsJournalEntry`, `EntryRules` | a missing name compared as equal; a rename to an invalid name accepted; an empty account ID; `HasSameContent(null)`; a tag with a control character | `AccountTests`, `BalanceObservedTests`, `AccountValidatorTests` |
| `GetAccountsHandler` | accounts listed newest first; a failure that is not an `AppError` swallowed | `AccountHandlerTests` (the fake store now takes a `CreatedAt`) |
| **The in-memory Budget store of the Application tests** | it never set `Bucket.CreatedAt`, so every `OrderBy(CreatedAt)` of the report handlers was a no-op in tests: buckets in reverse order passed | `InMemoryBudget` stamps `CreatedAt` on a first save, as the real store; `TheShares_AreInTheOrderOfTheBuckets_NotOfTheirNames` |
| `GetMonthlyReportHandler` | waivers of two plans subtracted instead of added; an ended plan with only a late payment or only a waiver in the month left out; a month whose income and spending cancel out without its section | `GetMonthlyReportHandlerTests` (3) |
| `GetPlanVersusActualHandler` | a series left out when it has figures in only some months, or when only one of two plans covers the range | `ReportPlanAndAllocationHandlerTests` (2) |
| `SetBucketHomeAccounts` | the failure of reading the accounts not covered | `SetBucketHomeAccountsHandlerTests` |
| `PlanSchedule`, `Goal` | at the last month a `YearMonth` holds (9999-12): accrual after it, the months left to settle and the month a goal is reached; a later plan paused from the month after today instead of its own first month; a goal held exactly at its limit after its target month | `PlanAheadAndBehindTests` (2), a `GoalTests` row |
| `FxRateCoverage` | today's set, published today, not used as the answer for today (a second call) | `FrankfurterFxRateProviderTests` |
| `EnumNameSerializer`, `MoneySerializer` | a stored enum as numeric text (`"1"`) read as a value; a money value with only one of its two elements read | `StrictReadingTests` (with the currency-as-integer and out-of-range-decimal cases) |

### Survivors accepted, and why

- **Equivalent** (the same kinds as in 1b): a boundary where both arms give the same value (`AllocationPlanner`, `RemainderPreselection`, `RepaymentSchedule`, `PlanSchedule`, `PlanMonths`, `BudgetState`); a `break` or guard that only ends a loop early (`PlanSchedule` 175-176 and 466, `RepaymentSchedule` 137, `GetPlanVersusActualHandler` 77, `ValidationBehavior` 35: with no validators the failures stay empty and the next handler runs all the same); `??=` caches; `First` against `FirstOrDefault` before a throw; `>>` against `>>>` on a byte; a removed `throw` after which the next read throws the same exception type, only with another message (8 JSON converters, 6 BSON serializers, `LedgerCollections` 60, `MongoLedger` 213, whose owner check `OwnerScopedCollection` repeats and is tested); unreachable arms (`ProportionalRepayment` 85-88, `JournalWriter` 204, `GetReconciliationHandler` 142, `PlanSchedule` 573, as plan amounts are strictly positive).
- **Equivalent in practice:** `MongoAccountsStore` 18, the journal's sort: the query by `ownerId` uses the `replay_order` index, so the rows come back in order without it. The sort stays, because only a sort guarantees an order; `AccountsJournalStorageTests.TheJournal_IsReadInReplayOrder_…` pins the order.
- **Covered elsewhere:** `GetHealth` (Api `FunctionTests`), which Stryker does not run for Shared.Infrastructure.
- **Races only a second writer reaches:** `LedgerIndexInitializer` 70, `ReferenceCollection` 139 and 261, `OutboxDispatcher` 188 and 192.
- **One-time setup, logging and guards for a programming error:** the class maps, registrations, `Currency` codes, option defaults, `Log…` calls and bug-only `throw`s. **Hand sample, all killed:** a stage 2 element name and the `Deposit` type name in `BudgetMongoMapping` (34 tests fail), an element name and the `Reversal` type name in `AccountsMongoMapping` (21), the `notPublished` mapping of `FxRateSet` (11).

### Replay and report speed (rule 6)

`ReplaySpeedTests` now also times the reports and reconciliation, on the same generated Budget histories plus an Accounts ledger (four accounts linked to seven buckets in three home-account groups, one balance observation a month: 240 or 480 entries) and FX sets stored for every calendar day beforehand (a network call fails the test). Warm medians in milliseconds, Release, local MongoDB, idle machine:

| | Realistic (5 years, 1,796 entries) | Large (10 years, 6,156 entries) |
|---|---|---|
| `GetBudgetOverview` | 25.7 | 83.8 |
| `AddDeposit` | 35.3 | 106.0 |
| `GetMonthlyReport`, a month in the middle / the current month | 29.3 / 33.1 | 100.9 / 94.5 |
| `GetNetWorthHistory`, 5 / 10 years | 40.9 / 40.0 | 100.5 / 102.3 |
| `GetJournal`, first page / a page after half the journal (50 rows) | 2.1 / 2.4 | 2.0 / 2.5 |
| `GetReconciliation`, today / a day in the middle (both ledgers) | 28.9 / 26.1 | 80.5 / 70.2 |

**Result:** the slowest warm median at the realistic size is 41 ms, at the large size 106 ms, both far below 200 ms: **no stored projection or snapshot is proposed.** The reports cost about one journal load and replay each, so they grow with the Budget journal; the journal page does not (the store pages it). The two net-worth ranges cost the same, because points before the first entry need no replay.

## Limits

- **Web project:** Stryker 5.1 cannot compile a Blazor WebAssembly project (it does not run the Razor source generators; even with every mutation removed its build fails). Its plain classes stay covered by the hand-made mutations of plan 1a steps 13 to 17 (29, all caught).
- **Api:** not mutated; it is thin by design (parse, send, map), and its integration tests caught the hand-made mutations of every step.
- **One-time setup** (second round, above) cannot be measured by Stryker; it is checked by hand and by the raw-BSON and JSON tests.
- Stryker's support for Microsoft.Testing.Platform is marked preview; every survivor above was checked by reading the code. Stryker's project analysis needs the target framework given explicitly (`target-framework` in the configuration), because this repository sets it in `Directory.Build.props`, and a checkout that has been built once (in a fresh clone its analysis fails).
- **Stryker leaves its mutated build in `bin/`.** An incremental build afterwards may keep it (one test failed for that reason during this audit). Rebuild with `--no-incremental` before running the tests or the app.
- **Stryker runs only the given test projects** (phase 2 round): code tested from another project shows as "no coverage" or survived, such as the kernel's replay order (tested in Budget.Domain until step 32) and `GetHealth` (Api tests). Check where a type is tested before writing a test.
- **Memory** (phase 2 round): the Infrastructure runs start many test processes against one MongoDB; with about 1 GB free on a 15 GB machine the run was stopped for low memory, and it passed with about 4 GB free. Hundreds of leftover test databases had piled up from earlier runs (327 dropped); clean them before a round.
- **Explicit tests run under Stryker** (phase 1b round): its MTP runner runs `[Fact(Explicit = true)]` tests while it captures coverage. With the timing tests present, the Budget.Infrastructure run timed out there and left every mutant untested ("Pending"); they are filtered out by `--test-case-filter` (skill `mutation-testing`).
- **Some hand-applied mutants do not compile here** (a `??=` turned into `=` leaves a field that is never read, IDE0052; a conditional turned into a constant, CS8601), although Stryker builds them, because Stryker compiles without the code-style rules. Apply such a mutant with `-p:EnforceCodeStyleInBuild=false -p:TreatWarningsAsErrors=false`.

## How to run it again

The commands, the clean-up of test databases and the replay timing are in the skill `mutation-testing` (`.claude/skills/mutation-testing/SKILL.md`). Recommended before closing a phase, next to the per-step mutations.
