# Step 24. Web: charts and category colours (C)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/24-charts-web`. (Step 16 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C8](decisions.md#c8), [C11](decisions.md#c11).
- **Goal:** four charts that follow DESIGN 12 (C8, C11).
- **What we do:**
  - Spike first: a line with a null gap, a tooltip with the currency in `pl-PL`, palette, legend under the chart on phones. Findings in the Result note; if a requirement fails, stop and ask before any alternative.
  - `CategoryColours` (plain class, tested).
  - Report tabs: net worth (line, period selector), plan versus actual (bars, Y from zero), allocation (donut, at most eight slices with "Other"), bucket history (line, from the bucket's menu). Each has "show as table" and CSV.
- **Done when:** every chart has a table with the same figures; gaps visible; both widths and themes.
- **Depends on:** 23. **Agent:** `frontend-implementer`.

## Decided before the step

Interpretations of C8, C11, C18 and DESIGN 4, 10 and 12; no new package, contract or stored shape. MudBlazor is 9.16.0 now; C8 was checked in the documentation of 9.13, so the spike checks 9.16.

1. **Tabs and address.** `/reports` has the tabs Monthly (first, unchanged), Net worth, Plan versus actual, Allocation and Bucket history. The tab and its choices are in the address (`tab=net-worth|plans|allocation|bucket`, `period=`, `bucket=<id>`), corrected with a replace like `month`; an unreadable value gets the default. The old links `/reports` and `/reports?month=` keep working. A tab loads its report when it is shown, not before.
2. **Bucket history** is a tab with a bucket choice; the bucket's actions on the Buckets screen link to it, archived buckets included.
3. **Period selector:** 6 months, 1 year (default), 2 years, 5 years, ending at the current month; `from` and `to` are always sent. Allocation is a current figure and has none.
4. **Leading months without data** are left out of chart, table and CSV alike: before `FirstEntryMonth` for net worth, before the first point with a non-zero amount for a bucket. Nothing left: an empty state.
5. **Net worth:** one line, in the reporting currency and the primary colour. A month without a rate is a gap, with a caption that says so (also for the current month offline, although the overview shows a total then). The table has per month the converted figure with its rate date or reason, and each currency's own amount. Amounts of different currencies never share a chart.
6. **Plan versus actual:** two bars a month, planned (neutral) and contributed (primary), Y from zero, for one series at a time: a currency's total or one bucket. A choice picks it.
7. **Allocation:** a donut with a slice per bucket with a share above zero, in the order of the assignment. Up to seven active user buckets: one slice each, and `Unallocated` in grey. From the eighth on: seven coloured slices and one grey "Other" that includes `Unallocated`, so never more than eight. The table lists every bucket by itself. A bucket below zero is in the table and named in a caption as not drawn. With a rate missing there is no donut, only the reason and the own amounts. The total is not called net worth and not compared with the overview's.
8. **Bucket history:** one line, `Available`, in the bucket's category colour (grey when it has none). The table and the CSV have the other figures of the point too.
9. **`CategoryColours`:** a plain class made from the active user buckets in creation order; it answers a bucket's colour by ID, never by a row's position. The colours are constants in `FinTrackTheme`. The overview card gets its marker from the same class (C11, DESIGN 4), decorative for a screen reader.
10. **Chart and table:** each tab has a "show as table" switch and *Export CSV* (C18). Values become `double` only at the chart; tooltip and table use `MoneyFormatter` on the DTO's decimals. The current month's point is labelled "Today"; every report says "As known on <day>". The chart has a text alternative.
11. **Slices:** spike; then colours, shared chart pieces and net worth; then the other three tabs and the marker.

**Spike findings (MudBlazor 9.16.0, in a browser at 360 and 1280 px, both themes, `pl-PL`).** No requirement failed.

- Common: `<MudChart T="double" Width="100%" Height="300px" MatchBoundsToSize="true" role="img" aria-label="...">`. Without `MatchBoundsToSize` the text is too small at 360 px. The legend is under the chart and wraps; `ShowLegend = false` hides it; `CanHideSeries` stays unset. `ChartPalette` takes hex values and `var(--mud-palette-...)`, which follow the theme.
- Gaps: `ChartSeries<double>.Data` is a `double?[]`; `ConnectNullPoints = false` leaves a gap in the middle and at the end. An isolated point is almost invisible without `ShowDataMarkers = true`.
- Tooltip: a `TooltipTemplate` (`RenderFragment<(SvgPath, string)>`) with `<MudBlazor.Charts.ChartTooltip Title Color X="0" Y="0" />` shows "maj 22 | 15 000,00 PLN" on hover and on tap (`ShowToolTipsOnTouch = true`). MudBlazor has already moved a template to the point, so any other X and Y double the offset. On lines and bars `path.Index` is the series and the point is found by `path.LabelXValue`, so the labels must be unique; on a donut `path.Index` is the slice. The default tooltip shows the raw double.
- Bars start at zero without an option. Twelve month labels overlap at 360 px: `XAxisLabelInterval` fixes it. Paired bars of 24 and 60 months are about 2 px wide at 360 px.
- `YAxisToStringFunc` formats the axis; the minus sign must be U+2212.

**Settled after the spike** (refines the block above):

- Item 6: on phones plan versus actual shows its table, with a caption that says why, for more than 12 months; on wide screens it draws every period (confirmed by the developer).
- Lines always have data markers.
- A small tested helper gives the X label interval from the number of points, for phones and for wide screens. The last label can be missing; the tooltip and the table name every month, and there the current month's point is "Today".
- A donut slice can be too small to see: legend and table have it.

**Settled between the slices:**

- There can be an `Unallocated` bucket per currency. The donut draws them as one grey slice "Unallocated", and as part of "Other" from the eighth active user bucket on. The table lists each.
- The monthly report has no `tab=` in its address. "Show as table" is not in the address. Changing tabs replaces the address and keeps the last choice made on each tab.
- The net worth table and CSV have the converted total and each currency's own amount, not each currency's converted amount.
- Bucket history without `bucket=`, or with an unknown one, shows the first active user bucket. The choice lists the active user buckets, then `Unallocated`, then the archived ones.

**Settled after slice B:**

- The plan CSV has every series with a bucket column; the chosen series is remembered on the page, not in the address.
- Bucket history on wide screens is three tables (balances; in and out; transfers and loans). On phones it is a row per month with the charted figure that opens on tap to every figure (decided by the developer: 60 full cards are too long). The CSV has one row per figure and month.
- The overview mark uses the overview's own bucket list (active, in creation order): no new request.
- The allocation CSV has the share as the Api's fraction. A zero balance in a foreign currency has no converted figure, as in the answer.
- Nothing above zero but a bucket below it: an information text, the caption and the table; the empty state is only for all zero.
- Without an active user bucket, bucket history shows the first choice (`Unallocated`).
- Refines item 8: for an investment bucket the figure is called "Invested", as on its overview card.
- Tooltips have one dark neutral background, not the series' colour: their text is white, and yellow is too light for it.

## Result (24 Dec 2026)

- **Built** as decided above; Web only, no new package, contract, stored shape or error code. `/reports` has the tabs Monthly, Net worth, Plan versus actual, Allocation and Bucket history, each new one with a chart, a table and a CSV. `CategoryColours` gives the colours to the charts and to the new mark on the overview cards. Every bucket on the Buckets screen links to its history. Docs: DESIGN 8 and 12, `.claude/rules/web.md`, a "Charts" section in GETTING-STARTED.
- **Review:** approved (0 critical, 0 major, 4 minor, 6 nits); every decision agreed, except the name of an investment bucket's figure. Fixed:
  - a late failed answer could show an error over a good one, and a tab that was left could overwrite the remembered series: `LatestLoad`, now also used by the monthly report, which had the first fault since step 9;
  - "Invested" for investment buckets; the guide; the day column of the plan CSV; the "Not drawn" caption with a missing rate; neutral resource keys.
  - Left: a stray `month=` stays in the address of the other tabs (harmless). The seventh colour, yellow, is faint as a line on a light background (DESIGN 4 fixes it; the table has the figures).
  - A second, narrow review of the fixes: approved; its wording findings are fixed.
- **Verified:**
  - Release build with 0 warnings; the full Release suite: total 4650, failed 0, skipped 3 (step 23: 4545).
  - In the browser on throwaway databases (dropped), `pl-PL`, 360 and 1280 px, light and dark: tables, CSV and tooltips equal to the Api's answers; gaps with the rates offline; 7, 8 and 9 buckets, a negative one, a single one, a missing rate; sizes after a resize; unknown, unreadable and archived `bucket=`; late and failing answers. Found and fixed: the table switch was 38 px high, tooltip text on yellow was hard to read, the switch showed on empty states. The fixes were checked again in the browser.
  - Hand mutations, all killed: a gap drawn as zero; the eighth bucket left out of "Other"; empty months in the middle dropped; the phone limit off by one; every load the latest; `Unallocated` taking a colour; an investment bucket named "Available".
- **Not verified:** CI (runs on the pull request); a real touch device (emulation only); a screen reader.
- **Follow-up (not from this step):** `ReadFunctionTests.Overview_Offline_ConvertsWithTheNewestStoredRate` stores an `FxRateSet` before its BSON mapping is registered. It fails when run alone, and when it runs first it makes the other tests that need rates fail (22 in one full run). Fixed on its own branch, `fix/rates-test-mapping`.
- *Merged as PR #115 (`759b388`); CI green on the pull request and on `main` (4650 tests, 3 explicit skipped).* The follow-up is PR #116 (`87b91d7`).
