# Step 31b. More currencies (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/31b-more-currencies`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C28](decisions.md#c28) (refines [C5](decisions.md#c5)), [C18](decisions.md#c18).
- **Goal:** 15 currencies instead of 3, with rates for past days too, and no currency able to break the others' rates (C28).
- **What we do (tests first, in this order, so the app works after each part):**
  1. **FX, before any currency is registered** (`backend-implementer` on Opus):
     - `FxRateSet.NotPublished`: optional element `notPublished` (codes asked and absent from the answer), `MapOptional`, not written when empty. No upcaster; `ref_fx_rate_ranges` is untouched.
     - `Parse` and `ParseSeries`: an absent quoted code goes to `NotPublished`; a code present but not a number above zero still refuses the whole answer, and so does a day without any quoted code. Only the bad-answer tests that expect a refusal for an absent code change.
     - `GetRatesOnAsync`: `FxRateCoverage` still picks the set (which day). A date is also uncovered when that set neither has a rate for an asked currency nor names it in `NotPublished` (which currencies); the request then starts at that set's date. All or nothing per date stays.
     - `ReferenceCollection.FillMissingAsync` (or an equally narrow name): one update per returned day already stored, an aggregation-pipeline update with `$mergeObjects: [<fetched rates>, <stored rates>]`, so a stored value always wins, and a union for `notPublished`. Order: insert missing sets, fill, refresh `fetchedAt` of the newest day, record the range. The answer of the same call merges in memory by the same rule.
     - `GetRateAsync`: today's newest set is used only when it knows both currencies (a rate or `NotPublished`); otherwise it fetches and stores the result, so a retired currency does not cause a request on every call.
     - Log the codes (never a rate) of currencies left out of an answer.
     - Tests: raw BSON of a set with and without `notPublished`, and of a pre-31b set (PLN and USD only) read unchanged; an old set filled once with its PLN and USD values and `_id` unchanged, then a second call without a request; two concurrent fills; a series starting before a currency's first day still answers the others; a retired currency is a gap without a second request; upgrade day (a set fetched today without the asked currency); offline on upgrade day keeps the old currencies' rates; a value published later fills a `notPublished` code. The CsCheck property's calendar gains a first day, a hole and a retirement per currency, and pre-31b sets: every success is the true rate, and every gap after a successful fetch was not published.
  2. **Kernel** (`backend-implementer` on Opus): register CZK, DKK, HUF, RON, SEK, GBP, CHF, NOK, CAD, AUD, CNY (2 decimals) and JPY (0).
     - `CurrencyTests` pins every code with its decimals and says that a code is never removed.
     - Zero decimals (JPY is the first): properties for `Money.Split`, `Money.Convert`, `MoneyJsonConverter` and storage (`"1235"`), `ProportionalRepayment.Distribute`, `Goal`'s required monthly amount (rounded up to a whole yen), automatic allocation, and a transfer JPY to EUR (rate at 12 places). The code reads `DecimalPlaces` everywhere, so these should pass unchanged; a failure is a bug to fix here (in Budget: `ledger`).
     - Correct the remark in `NetWorthValuation` that the supported currencies always come together.
     - The live test (`AgainstTheRealService`, explicit) asks ten years for every currency within the 5 s limit, and a day in 1999 (CNY not published, the others answered).
  3. **Web** (`frontend-implementer`):
     - One list, `CurrencyChoices.All` (PLN, EUR, USD, then by code), replaces the lists in `AccountFormModel`, `BucketFormModel`, `EntryFormModel` (used by `AllocationFormModel` too) and `SettingsFormModel`. A test requires it to hold exactly `Currency.All`, and a `Currency.<code>` text for each. The fields stay `MudSelect` (C28); check that the open list scrolls and stays on screen at 360 px.
     - `SettingsFormModel.Preview` would throw for JPY (`Money.From(1234.56)`): use `Money.Round`. First run prefills the region's currency (`en-GB` now GBP, `ja-JP` JPY); the fallback is named explicitly as PLN, not "the first of the list".
     - The entry form offers `Unallocated` for the reporting currency and the currencies of the owner's buckets, not for all 15 (C28).
     - Tests: `MoneyInput` and `MoneyFormatter` for JPY (`1,235`; `1.5` refused with a text that reads well for 0 decimals); `CsvWriter` for JPY. The chart axis keeps its two decimals: a tick is not an amount.
  4. **Docs:** ARCHITECTURE 2.2 (how reference data is written), 3 (the currencies, current and historical rates), rows in `docs/DECISIONS.md`, DESIGN (the currency list's order, the precision examples), `.claude/rules/backend.md` (FX rates), CLAUDE.md (C1 to C28), GETTING-STARTED (*First run*, *Exchange rates*: the list, CNY rates from 13 Jan 2000, what happens when a currency is no longer published, the backup below).
- **End to end** (`fintrack_e2e_31b`, network on): before the first start, seed `ref_fx_rates` with pre-31b sets (PLN and USD only, published values) for the last three month ends and the newest rate date (`fetchedAt` today), and `ref_fx_rate_ranges` with ranges covering the month ends.
  - Buckets in PLN, CHF and JPY with opening balances three months back: the Overview's total, the net worth report and the monthly report are converted on the same day, without a gap.
  - The seeded sets keep `_id` and their PLN and USD values and gain the other currencies. Restart offline: the same figures.
  - Switch the reporting currency to JPY: amounts in JPY have no decimals anywhere; a deposit of `10.5` JPY is refused; an allocation of 100 JPY over three loans sums exactly.
- **Done when:** the above holds; all four currency fields at 360 and 1280 px, light and dark; databases of earlier steps read unchanged.
- **Rollback:** a build from before this step cannot read a database that holds a new currency or a `notPublished` (strict reading), so take a backup before the first start on real data.
- **Depends on:** 31. **Agent:** `backend-implementer` on Opus (FX and kernel), then `frontend-implementer`; docs and the end-to-end run by the orchestrator.
- **Result (26 Dec 2026):**
  - **Built:** `FxRateSet.NotPublished`, `FxRateCoverage.FetchFrom`, `ReferenceCollection.FillMissingAsync` (one atomic update per set, stored values win); 12 more currencies in `Currency`; `CurrencyChoices.All` for every currency field; the docs the step names. No ledger, Money or JSON code had to change for JPY.
  - **Verified:** Release and Debug builds with 0 warnings; the full Release suite: total 5231, failed 0, skipped 3 (step 31: 5137).
  - The live test, run once: ten years of every currency in 0.5 s (2.5 s with storing), filling 2,560 old sets in 1.9 s, June 1999 to today in 1.1 s (5.9 s with storing) with CNY recorded as not published.
  - End to end on `fintrack_e2e_31b` (dropped; the app was stopped), every row of the step passing: PLN, CHF and JPY converted without a gap in the Overview and both reports; the seeded sets kept `_id`, PLN and USD and gained the others, with one `latest` and one series request; the same figures offline; JPY without decimals on every page, in the tooltips and in the CSV files; `10.5` JPY refused in the form and over HTTP; 100 JPY over three loans as 34, 33 and 33. First run prefills GBP, JPY and CHF by region, otherwise PLN. A SEK adjustment works when only an account holds SEK.
  - Found by the run and fixed: on low phone screens the bottom navigation covered the end of an open list (SEK could not be tapped at 360x667). It now lies below open lists and menus, checked again with touch at 360x667 and 360x560.
  - Hand mutations: 5 of 5 caught (the fetched value wins; today's set used without the asked currency; no fill; the fetch starts at the date instead of its set; no `Unallocated` for a reconciliation in an account's currency).
  - Review: approved twice (before and after the navigation fix), no open findings.
- **Decided with the developer during the step:** `scripts/dev/verify.ps1` crashed whenever Sonar had findings (`-SkipLast` with `-First`), so it could not record a pass; fixed on this branch, one line, no criterion changed.
- **Decided during the step:**
  1. After a fill, `notPublished` is the union minus every code that has a rate, so a code is never in both places.
  2. `UpsertAsync` replaces the whole document except `_id` (it only set fields before), otherwise an old `notPublished` would stay beside a new rate.
  3. A code left out of today's set stays a gap until the set is fetched again, normally the next UTC day; a publication later the same day is not noticed. That is for current rates: as a past date the gap is final, unless a later time series returns that day.
  4. A request on every call remains in two unusual cases, accepted: `latest` answers with an older date than the newest stored set, and a series answer omits a stored day that lacks the currency.
  5. A first lookup back to 1999 takes about 6 s, nearly all storing (the 5 s limit covers the request, 1.1 s); accepted, once per range.
  6. `Unallocated` in the entry form counts archived and system buckets too, and a target that a link or a reconciliation names is always offered. The Allocate form still offers `Unallocated` of the payment's currency.
  7. "Too many decimals" has its own text for currencies without decimals (`.WholeUnits`); no error code changed.
- **Not verified:** CI (runs on the pull request); a real phone; a stage 2a database in the browser (the stored formats of earlier steps are covered by the raw-BSON tests only). 7 Sonar findings are left (cosmetic; most are older than this step).
- *Merged as PR #139 (`5537ade`); CI green on the pull request and on `main` (5231 tests, 3 explicit skipped).*
