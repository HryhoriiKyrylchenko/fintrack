# Step 30. Database-side journal paging and a type filter (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/30-journal-paging`. (Step 22 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C19](decisions.md#c19), [C22](decisions.md#c22).
- **Goal:** the Journal reads one page, not the whole journal (C19).
- **What we do (tests first):**
  - `IBudgetStore` paged read; MongoDB range query with every filter (bucket on all its fields, plan and loan with dependents, `types`); the reversal index.
  - The Budget journal holds no `BalanceObserved` since step 17 (C22), so neither the bucket filter nor the paged query has a case for observations.
  - `types` takes Budget's entry types. `BalanceObserved` is still a member of Budget's V1 `JournalEntryType` (C22: kept until a `V2`), but it is never stored there: a filter naming it is accepted and matches nothing (documented on the property; a handler test pins it). Recorded balances have their own history on the Accounts tab (`GetAccountBalanceHistory`, step 17), which is not paged: an account has a few observations a month.
  - Tests: the paged answer equals the in-memory answer of 1b on generated journals (a property against the old handler kept in the test project; the generators make no observations), owner isolation, the cursor across pages with additions in between.
  - Contract `types` additive.
- **Done when:** the pinned journal JSON unchanged except the new optional filter.
- **Depends on:** 22 (and so 17). **Agent:** `senior-implementer`.

## Decided before the step (interpretations of C19, reported to the developer)

- **`types` and reversals.** A reversal follows the entry it cancels, as in the bucket, loan and plan filters: `types=Deposit` answers deposits and the reversals of deposits. Naming `Reversal` answers every reversal, whatever it cancels. *Why:* the Web switch that the filter replaces (step 31) hides definition entries together with their reversals; with a filter on the entry's own type only, it could not. *Rejected:* the own type only.
- **`types` on the wire** is one query parameter with V1 names separated by commas (`types=Deposit,Transfer`). An empty value, an unknown name or a number is 400 `validation.failed`, rule `QueryFormat`, at `types`. Absent is no filter. In the query object an empty list or an undefined member is refused by the validator. A repeated name is harmless. `BalanceObserved` is accepted and matches nothing.
- **Store contract, free of MongoDB:** a filter record (bucket, loan, plan, dates, types), a replay position to continue after, and a limit; entries come newest first. Two more reads: entries by ID, and the reversals of given entry IDs. The handler builds the DTOs from the page and the few entries it refers to (a borrow, a `PlanCreated`, a `PlanPaused`).
- **Consistency:** the reads of one page go through `BudgetStateLoader` with the version read before and after and the same attempts and conflict as `LoadAsync` (rule 7). The whole journal is not read.
- **Reversals under a filter:** the dates and the cursor apply to the reversal itself, the bucket, loan, plan and types to the entry it cancels, whatever that entry's date.
- **Index:** `budget_journal` (`ownerId`, `reversedEntryId`), only for documents that have the field, not unique (the ledger version and the domain already allow one reversal per entry). The queries' plans are checked by tests. No other index: the definition entries of a bucket are looked up on the server, and the timing is measured in the verification run.
- **Failures** keep their order and codes: bucket, loan, plan not found.

## Decided during the step (refines the decided block)

- **An unknown stored type** matches every bucket in the bucket filter, so reading it fails, as elsewhere; a mapped type without a condition throws.
- **A stored `BalanceObserved`** (a database not migrated in step 18) fails a journal page only when the page reaches it, so a page filtered by loan, plan or `types` still answers. Every other Budget read fails as before.
- **Parallel reads** (the developer's choice, 26 Dec 2026). A bucket page makes up to 12 small reads (13 when a plan is named too). The independent ones run at the same time, which leaves about 8 waits in a row instead of 12: the version; the buckets, the loans lent, the plans and the reversed IDs; the pauses; which reversed entries match; the page; the referred entries and the reversals; a second round of referred entries; the version. Every read lies between the two version reads, also when one fails (rule 7). The loader's part is pinned by `BudgetStateLoaderTests`; the store's part is tested for its results only, because a test of its timing needs a new test pattern.
- **No index for a bucket's loans, plans and pauses:** the server scans the owner's entries for each. See the timing below, and ARCHITECTURE 2.5 for what to measure in the cloud.
- **The cursor's date bound** in `JournalPageQuery.Range` is a safeguard: no test catches its removal (below).
- **`InternalsVisibleTo`** from Budget.Application to the Infrastructure integration tests, for the reference handler.
- **Agent files:** `.claude/agents/ledger.md` and `code-reviewer.md` name `JournalPageQuery.TouchesBucket` instead of the bucket filter in `GetJournalHandler` (the developer agreed).

## Result (26 Dec 2026)

- **Built:** `GetJournal.Types` and `RequestValues.QueryNames`; `JournalFilter`, `JournalPage`, `BudgetStateLoader.LoadJournalPageAsync`; three reads in `IBudgetStore`; `JournalPageQuery` and `MongoBudgetStore`; `limit` and `FindIdsAsync` in `OwnerScopedCollection`; the partial index `reversed_entry`, created at the next start of the Api. ARCHITECTURE 2.2, 2.5, 2.6 and 4.2, two DECISIONS rows, `.claude/rules/backend.md`. No change in the Web app (step 31 uses the filter), and no stored entry changes.
- **Found in the verification run:** no defect in the code. A paging loop in `JournalPageReadTests` ran forever on a cursor that does not move on; it now fails.
- **Found in review:** approved, no critical or major finding. Fixed: comments and the DECISIONS row that gave a wrong reason for the missing index; the comment on the date bound; the missing DECISIONS row for the same region; a plan test for filtered pages after a cursor. Accepted as it is: the property test names a loan in only about a tenth of its cases (the reviewer's estimate); loan histories are also read through MongoDB in other tests.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 5126, failed 0, skipped 3 (step 29: 5052). The page equals the 1b handler (`PhaseOneJournalHandler`) on generated journals in MongoDB.
  - End to end on `fintrack_e2e_30` (dropped; the app was stopped): 169 HTTP and 46 UI checks, all passing. Paging, the bucket, loan and plan filters, reversals, `types` alone and combined, each 400 and 404; both widths and themes.
  - Timing with 6,000 entries (Debug Api, local MongoDB 9.0.8, 25 per page, median of 25 requests): unfiltered 10 ms, a bucket 25 to 45 ms, a loan 24 ms, a plan 37 ms, `types` with few matches 18 to 23 ms, a page after 4,000 entries 8 ms. The overview, which replays the whole journal, took 2,084 ms: an upper bound for the old read, not the same work.
  - Hand mutations, 6 of 7 caught: `$lte` on the ID in `Range`; every reversal passing the type filter; the lender's loans left out of `Repayment`; `limit` instead of `limit + 1`; each `Task.WhenAll` of the loader replaced by awaiting its tasks in turn (caught by the case where the first one fails). Survivor: the cursor's date bound left out, also with a bucket, loan, plan or `types` filter. MongoDB 9.0.8 reads nothing above the cursor without it.
- **Not verified:** CI (runs on the pull request), and so MongoDB 8.0's query plans; timing in Release or against Atlas; the Journal's switch and date pickers in the UI (unchanged).
- *Merged as PR #134 (`06d9329`); CI green on the pull request and on `main` (5126 tests, 3 explicit skipped).*
