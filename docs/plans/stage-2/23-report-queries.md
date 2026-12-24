# Step 23. Report queries over time (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/23-report-queries`. (Step 15 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md).
- **Goal:** the data behind every Budget chart (13.1).
- **What we do (tests first):** each query with documented DTOs, from step 6 and step 7, and pinned JSON:
  - `GetNetWorthHistory`: points per currency and converted, gaps with reason and rate date;
  - `GetBucketHistory`: month-end available and net contributed, the month's deposits, spends, transfers in and out, borrowed and repaid;
  - `GetPlanVersusActual`;
  - `GetAllocationShares`: converted amount and share as a decimal fraction; all or nothing on rates.
- **Done when:** scenario rows 12 to 15 hold in handler tests; offline gives gaps, never values.
- **Depends on:** 22 (the Accounts block is complete). **Agent:** `implementer`.

## Decided before the step (24 Dec 2026, recommended and taken)

Decisions [C5](decisions.md#c5) and [C6](decisions.md#c6). No stored shape, entry type, command, package or error code is added. All four queries are read only, in `Contracts/V1/Reports`, every field documented; "as known today" (`knownOn` in each answer); `settings.not_found` before the first run.

1. **Range** (net worth, bucket history, plan versus actual): `from` and `to`, both optional `yyyy-MM`, both ends included.
   - `to` defaults to the current month in the owner's time zone; `from` to eleven months before `to` (twelve points), never before `0001-01`.
   - Checked in this order after the settings: either month after the current one is `report.month_in_future`; `from` after `to` is `validation.failed`, rule `MonthOrder`, at `from`; more than 120 months is `validation.failed`, rule `RangeTooLong`, at `from`. The limit keeps one request bounded (replay points, and one time-series request of rates). One helper resolves the range for all three.
   - Every month of the range has a point, months before the first entry included.
2. **`GetNetWorthHistory`** (`GET /v1/reports/net-worth?from=&to=`): net worth as in the monthly report (step 8: the sum of `Available` over every bucket of a currency).
   - `currencies`: each currency with a non-zero net worth at any point of the range, the reporting currency first, then by code. Every point lists all of them, zero included, so a series has a gap only where a rate is missing.
   - A point: `month`, `day`, per currency the amount and its `ConversionDto?`, and `reporting` (`ConvertedTotalDto`, step 8: all or nothing per point, with the rate date or the reason).
   - One `GetRatesOnAsync` call for the days that need a rate; today for the current month; never `GetRateAsync`. The conversion code of `GetMonthlyReportHandler` is shared, not copied, and that report's behaviour stays the same.
   - `firstEntryMonth`: the month of the owner's first effective entry that moves money, or `null`. The Web's "All" period needs it (step 24).
3. **`GetBucketHistory`** (`GET /v1/reports/buckets/{id}/history?from=&to=`): in the bucket's own currency, no conversion. Any bucket of the owner: archived, investment (at net invested) and `Unallocated` too; an unknown one is `bucket.not_found`.
   - A point: `month`, `day`, `available`, `netContributed`, `outstandingPrincipal`, and the month's `openingBalance`, `deposits`, `spends`, `transfersIn`, `transfersOut`, `adjustmentsUp`, `adjustmentsDown`.
   - "Borrowed and repaid" needs four figures, since a bucket can be a lender and a borrower: `lentOut` (principal lent from it), `repaidToBucket` (repayments of those loans), `borrowedIn` (principal that arrived in it), `repaidFromBucket` (repayments it paid).
   - Identities, as property tests: the change in `netContributed` = openingBalance + deposits + transfersIn - transfersOut - spends + adjustmentsUp - adjustmentsDown + borrowedIn - repaidFromBucket; the change in `available` = that - lentOut + repaidToBucket.
4. **`GetPlanVersusActual`** (`GET /v1/reports/plan-versus-actual?from=&to=&bucketId=`): per month what the plans accrued and what was contributed to them (`PlanSchedule.StandingAt` on today's state, as step 8's plan rows).
   - `buckets`: one series per bucket with a plan that covers a month of the range or has a non-zero figure in it, the sum over its plans, in creation order; `currencies`: the totals per currency, never converted.
   - Deposits without a plan are not in it. The current month's accrual is the whole month's. `bucketId` limits both lists; an unknown one is `bucket.not_found`, a bucket without plans gives empty lists.
5. **`GetAllocationShares`** (`GET /v1/reports/allocation`): today's `Available` of every active bucket and `Unallocated`, in creation order, archived buckets left out.
   - It is a current total, so it uses `GetRateAsync` as the overview does (the newest stored rate offline, with its date), and the two screens agree. All or nothing: with one needed rate missing, `total`, every converted amount and every share are `null` with the reason, and the own amounts stay. A zero amount needs no rate.
   - `share` is a decimal fraction rounded to six places. An investment bucket's net invested can be negative, and a negative share cannot be drawn: that bucket has its amount and a `null` share, and `total` (what the shares are of) sums the amounts above zero. With a total of zero every share is `null`.
   - Each bucket is converted by itself, so the total can differ from the overview's by minor units.
6. **Slices:** first contracts, handlers and their tests; then functions, pinned JSON, owner isolation and the docs.

**Settled between the slices** (refines the block above):

- The three range answers carry the resolved `from` and `to`: an empty plan-versus-actual answer has no points to read them from.
- A bad range is reported before an unknown bucket.
- Plan versus actual: a "non-zero figure" is an accrued or contributed one. An ended plan that only carries a shortfall or a waiver is not listed, since the report shows neither.
- "Creation order" is the buckets' own (`createdAt`, then ID), not their plans'.
- Allocation: a bucket has its own amount and a `conversion`, which is `null` for the reporting currency, a zero amount and a missing rate. A zero amount has share 0 when the total is above zero. The total's rate date is the oldest one used, as on the overview.
- Net worth: the reporting currency is not listed when it is zero at every point, as in the monthly report.
- Settled after slice 2: `share` is a JSON string like every decimal, at most six places and not padded. Unreadable route and query values are reported together, before the settings check.
- Settled after the verification run and the review:
  - Offline, the net worth history's current month is a gap when today's rate is not there, although allocation and the overview show the newest stored rate: as in the monthly report, a gap is never filled with another rate. Step 24 needs a caption for it.
  - Corrects item 5: allocation and the overview use the same rates, but the totals differ by the buckets below zero (left out here, subtracted there) and by minor units. Step 24 must not label the allocation total as the overview's.
  - Corrects item 1: the 120 months bound the replay points. The rates are one request, but it runs from the earliest missing day to today, not to `to`.
  - Corrects item 4: the figures come from `PlanSchedule.ActivityIn`, equal to `StandingAt` month by month.
  - The sign that decides a `null` share is the own amount's, not the converted one's, which can round to zero.

## Result (24 Dec 2026)

- **Built** as decided above, read only, with no new stored shape, entry type, error code or package. Contracts V1 `Reports`: the four queries and their DTOs, every field documented. Application: four handlers over shared code (`ReportRange`, `NetWorthValuation`, `EffectiveEntries`, `PlanMonths`), which `GetMonthlyReportHandler` now uses too, with its behaviour unchanged. Api: `GetNetWorthHistoryFunction`, `GetBucketHistoryFunction`, `GetPlanVersusActualFunction`, `GetAllocationSharesFunction`. Docs: ARCHITECTURE 13.1, a DECISIONS row, the API table of the plan.
- **Review:** approved with nits (0 critical, 0 major, 4 minor, 5 nits); every decision above was agreed. "Creation order" matches `GetBuckets` (C11).
  - Fixed: two wrong claims in the docs (the allocation total against the overview's, what the 120 months bound); a negative amount that converts to zero got share 0 instead of `null`; missing tests for creation order (the in-memory store now returns the newest bucket first), the owner's time zone, a bad range before an unknown bucket, and unreadable values reported together before the settings; the offline current month and the all-or-nothing rates per day are documented.
  - Fixed at the developer's request: plan versus actual no longer calls `StandingAt` for every month but the new `PlanSchedule.ActivityIn`, one pass over the range with the same check of the contributions (a property test holds it equal to `StandingAt` month by month). For 120 months of one plan in a Debug build: about 2.5 to 9 ms before and under 0.1 ms after once warm; for a plan starting in year 1, about 1 s before and under 0.1 ms after. `.claude/rules/backend.md` names allocation as the exception that uses `GetRateAsync`.
  - A second, narrow review of all these fixes: approved, two wording nits, fixed.
- **For step 24:** colours come from the active user buckets, not from a row's position (`Unallocated` stands among the others in allocation, and plan versus actual can list archived buckets).
- **Verified:**
  - Release and Debug builds with 0 warnings; the full Release suite: total 4545, failed 0, skipped 3 (step 22: 4482); `BudgetModelTests` with `CsCheck_Time=20` passed. The Debug build and the end-to-end run below were before `ActivityIn`.
  - End to end on a throwaway database (dropped): rows 1 to 11 seeded through the Api and rows 12 to 15 as in the scenario, 95 checks; net worth equal to the monthly report's for the three months; allocation's amounts and rates equal to the overview's; 120 months with no stored rate in about 1.1 s with one rate request; offline gaps without values, and allocation on the stored rate or, with none, all `null` with the reason; the four queries wrote nothing.
  - Hand mutations, all killed: a reversed entry counted, lender and borrower swapped, plans read from a past month end, a negative bucket in the total, the limit off by one in both directions; after the review, both creation orders removed, the share's sign taken from the converted amount, today taken from UTC in the net worth history.
- **Not verified:** CI (runs on the pull request); an archived or a negative bucket in allocation over HTTP (handler tests only); Stryker.
- *Merged as PR #114 (`27a5ba8`); CI green on the pull request and on `main` (4545 tests, 3 explicit skipped).*
