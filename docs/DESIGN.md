# FinTrack UI design guide

Place this file at `docs/DESIGN.md`. It defines the look and behaviour of the front end. Components never hard-code colours, sizes or fonts; they use the theme tokens below.

## 1. Principles

1. **Numbers first.** This is a tool for reading money. Amounts are the most prominent element on every screen; decoration is minimal.
2. **Calm, not flashy.** One accent colour. Colour is used to carry meaning (state, gain or loss, category), never for decoration.
3. **Light and dark from day one.** Every colour is a token with a light and a dark value. The user can switch; the default follows the system setting.
4. **Mobile first.** Every screen works at 360 px width and scales up. The app is meant to be installable as a PWA later.
5. **Never colour alone.** Gain and loss, warnings and states always have a sign, icon or label in addition to colour.
6. **Confirm before writing.** Anything that writes to the journal shows a clear summary first (this matches the draft-and-confirm flow in the specification).

## 2. Component library

- **MudBlazor** (MIT). Use its components, grid, theming and icons (Material icons). Do not add a second component library.
- Charts: MudBlazor charts first. If they are not enough for portfolio history, propose one chart library and ask before adding it.
- Custom CSS is the exception. When needed, it uses the CSS variables that MudBlazor generates from the theme.

## 3. Theme: "Indigo" (default)

Define these in one `MudTheme` (`PaletteLight` and `PaletteDark`). Chosen because indigo does not collide with green and red, which are reserved for gain and loss.

| Token | Light | Dark | Use |
|---|---|---|---|
| Primary | `#4F46E5` | `#818CF8` | Main actions, links, selected state, progress |
| Background | `#F8FAFC` | `#0B1020` | Page |
| Surface | `#FFFFFF` | `#151B2E` | Cards, tables, dialogs |
| Surface variant | `#F1F5F9` | `#1E2640` | Table header, hover, inputs |
| Text primary | `#0F172A` | `#E5E7EB` | Main text and amounts |
| Text secondary | `#64748B` | `#94A3B8` | Labels, captions |
| Divider | `#E2E8F0` | `#273049` | Borders, separators |
| Success / gain | `#16A34A` | `#4ADE80` | Positive result, goal reached |
| Error / loss | `#DC2626` | `#F87171` | Negative result, rejected operation |
| Warning | `#D97706` | `#FBBF24` | Shortfall, limit close, stale price |
| Info | `#0284C7` | `#38BDF8` | Neutral hints, drafts |

Rules:

- Primary is the only brand colour. Do not introduce a secondary brand colour. In MudBlazor's palette, `Secondary` and `Tertiary` are set to the text-secondary grey, so `Color.Secondary` means muted text, never a second accent.
- The tokens live in one file, `src/Web/FinTrack.Web/Theme/FinTrackTheme.cs`; `wwwroot/css/app.css` uses only MudBlazor's CSS variables (`var(--mud-palette-...)`).
- Check text contrast (WCAG AA, 4.5:1) when a token changes.
- Semantic colours mean one thing each: success = gain or done, error = loss or failure, warning = needs attention, info = neutral notice.

## 4. Category colours (buckets, sections, chart series)

A fixed, colour-blind-safe set, assigned in this order and reused consistently for the same bucket or section:

`#0072B2`, `#E69F00`, `#009E73`, `#CC79A7`, `#56B4E9`, `#D55E00`, `#F0E442`, `#999999`

Beyond eight series, group the rest as "Other". The system items `Unallocated` and `Pending` always use the grey `#999999`.

Buckets (phase 2, plan 2 C11): the first seven colours go to the active user buckets in creation order, so a bucket has the same colour on every chart and on its overview card; from the eighth bucket on, "Other" in grey with `Unallocated`. Only archiving or unarchiving changes the assignment.

## 5. Typography

- Font: **Inter** for everything, with the system sans-serif stack as fallback.
- All amounts, quantities and percentages use tabular figures (`font-variant-numeric: tabular-nums`) so digits align in columns.
- Scale: page title 24, section title 18, body 14 to 16, caption 12. Two weights only: 400 and 600.
- Key figures on cards (balance, portfolio value) are 24 to 28 px, weight 600.

## 6. Numbers and money

- Always show the currency's ISO code next to an amount (`1 234,56 PLN`, `USD 1,234.56`), never a symbol: `$` is shared by many currencies and a locale's own symbol belongs to its own currency. The code goes where the owner's locale puts its currency symbol, joined by a no-break space. Never show a bare number where currency could be unclear.
- Amounts use the precision of their currency (`Currency.DecimalPlaces`: PLN, EUR and USD have 2, some currencies 0 or 3); input with more decimals is rejected, never rounded. Crypto quantities: up to 8 significant decimals, trailing zeros trimmed. Percentages: 1 or 2 decimals.
- Thousands separators follow the user's locale setting.
- Gain and loss: explicit sign and an arrow icon plus colour (`+2.4% ▲` in success, `−1.1% ▼` in error). Use the real minus sign.
- A negative amount starts with the real minus sign (`−`, U+2212), before the currency code too (`−PLN 12.30`), whatever the locale's own pattern; movements may show `+` for money in. Money is shown only through `MoneyFormatter` (the `Amount` component) and read only through `MoneyInput`, which accepts the locale's own decimal separator and grouping and rejects anything else instead of guessing (`12.50` typed in `de-DE` is not an amount).
- Amounts in tables are right-aligned; labels are left-aligned.
- A converted total shows its reporting currency and the rate date in a caption or tooltip.
- Numbers, dates and times are formatted by the owner's locale setting, and times are shown in the owner's time zone, both from Settings (not the browser's).
- A stale or manually overridden price is marked with a warning icon and a tooltip.

## 7. Language

- English only for now. Every visible string comes from resource files, so other languages can be added later without code changes.
- No text built by joining fragments; use full sentences with placeholders.
- Leave room in layouts: translated text is often 30% longer.

## 8. Layout

- Spacing on an 8 px grid (4 px for dense table cells).
- Navigation: left drawer on desktop, bottom navigation on mobile. Top-level items: Overview, Buckets, Plans, Loans, Investments, Reports, Journal, Settings (phase 2's navigation with More: below); an item appears once its page exists. Overview is the start page (`/`). The bottom navigation shares the width equally, each item at least 60 px (six items fit in 360 px); a seventh item needs its own layout: decided in phase 2 (More, below). The system status page (does the app reach its server and database) sits under Settings (`/settings/status`), and Settings stays highlighted there.
- First run: until the settings are saved, the app shows only the setup screen, without navigation; when the server cannot be reached at start, it shows why and a retry.
- Overview shows: totals in the reporting currency, a card per bucket (available, progress to limit, due by plan, open loans), and the items that need attention. In phase 1a: the total in the reporting currency with its rate date (or why it is missing), the total of each currency when there is more than one, and a card per bucket with its available amount ("Invested" for an investment bucket); `Unallocated` only while it holds money. Each card has its bucket's colour (section 4) as a decorative mark beside the name, the same as on every chart. From phase 1b each card adds, when they apply: progress to its limit (a bar with both amounts, never colour alone), due by plans, a shortfall (warning colour with an icon and a label), and the amount lent out with the number of open loans. "Needs attention" sits above the cards: plan shortfalls, loans behind their repayment plan, and buckets at their limit with an active plan, each linking to its plan or loan.
- Overview extras as built (phase 1b): under the card's figure, after a divider. Progress reads "X of Y" (what the bucket holds towards the limit, not what is available) with the caption "Saved towards the limit"; the bar rounds down to a whole percent and never passes 100, so a bucket just under its limit never looks full, and "Goal reached" (success colour, icon and text) comes from the server alone. "Due by plans: X" and the shortfall label with its amount appear only above zero; "Lent out: X in N loans" with *View loans* only with open loans. "Needs attention" sits between the total and the bucket cards and is hidden when empty; each item is one sentence naming the plan or loan as the Plans and Loans screens do, with the amount and the month it began (a loan's overdue amount counts months before the current one only, and says so), a warning icon for shortfalls and loans behind and the goal icon for a bucket at its limit; links: *Open plan* (`/plans/{id}`) or *Open loans* (`/loans`), and one action: *Contribute* on a shortfall, *Repay* on a loan behind. If the plans or loans cannot be read, items are named by their bucket and a line says so. From phase 2 (step 26) a bucket with a limit and a goal date, while the limit is not reached, adds two lines under the progress: "X a month to reach Y by <month>" (or "The goal date, <month>, has passed"), then "On track for <month>", "Expected in <month>, after the goal date" or "Not reached with the current plans", the last two with a warning icon. Every figure is the server's; the card only compares the two months.
- Journal (phase 1b): entries that move no money (plan, pause, waiver, limit and repayment-plan changes) carry a "No money moved" label with an icon and show their values in the line ("Car: limit 1 000,00 PLN", "Spare: no limit", "Loan from Cushion: 250,00 PLN a month from November 2026"); the Amount column shows only money that moved. A reversed entry without an amount has its line struck through. A switch hides these entries (and reversals of the loaded ones) on the pages loaded so far. Plan and loan filters come from the plan page (*Show in the Journal*) and the loan's history (*Open in the Journal*), appear as removable boxes that wrap on phones, and live in the address (`?bucketId=`, `?planId=`, `?loanId=`); a deposit or transfer towards a plan links to it.
- Plans (`/plans`, `/plans/{id}`, phase 1b): the list is grouped by bucket (one table with a header row per bucket on wide screens, so the columns line up; cards on phones), showing the amount a month, the months, a status label, due now, the shortfall and a prepayment; ended plans that owe nothing appear with *Show ended plans*. Status labels, each an icon and text: Active, Paused, Goal reached (success colour, for `LimitReached`), Ended; a shortfall is a separate warning label, not a status. A plan has no name: it is named "<bucket>: <amount> a month from <month>". The detail page shows the figures, the amounts by month, the pauses (Change, Resume) and the month table (stacked rows on phones): Paid, Partly paid, Unpaid, Waived, "Paused - end moves" (shift), "Skipped - end stays" (skip), Capped by the limit, and Upcoming for months after the current one, which are muted and captioned as a projection; the current month is marked; waived amounts show only above zero. Every action is a dialog with a summary before it writes; waiving names the plan and the amount and says that no money moves.
- Limits, plan links and repayment plans (phase 1b): the Buckets screen shows each bucket's limit (a column on wide screens, a line on cards) and a "Goal reached" label (success colour, icon and text) when what the bucket holds is at or above it; *Set limit* opens one dialog that sets, changes and removes the limit ("No limit" switch while one exists), from today, and its summary warns when the new limit is at or below what the bucket already holds (the goal counts as reached). A deposit or transfer may choose a plan of the receiving bucket ("None (one-time)" by default, never preselected), named as on the Plans screen with what it asks for now; *Contribute* on a plan opens the deposit form with its bucket and plan chosen. Loans show a repayment plan in words with what is expected by now, and a warning label "Behind" with an icon when behind; *Repayment plan* opens a dialog for the amount a month and the first month (not before the month of the borrow). A change that would change nothing is refused before sending. From phase 2 (step 26) the limit dialog also has a "Goal date" month field ("No goal date" switch; from the current month, though a stored month that has passed may stay; hidden while "No limit" is on). Only what changed is sent, the limit first and then the goal date, and the summary names only that; a note without a limit change is refused. When the limit is saved and the goal date fails, the dialog says so with the reason, and a retry sends only the goal date; if the goal date's answer was lost, it says that it is not known whether the date was saved. After a lost answer, the limit or the goal date is sent again even when changed back (the goal date not with "No limit", nor a stored month that has passed: the dialog then says that it is not known whether it was saved); while the limit is not known, the summary says that the one it shows may be out of date. Removing the limit keeps the goal date, and the summary says so, and says when a change of the goal date is not saved.
- Allocation (`/allocate`, phase 1b): reached from *Allocate a payment* on the Overview, from the Repay form when the amount is above what the loan owes (*Split the payment instead*, which carries the source, the amount, the date and the loan over), and from *Repay all loans of <bucket>* on the Loans screen (shown for an active lender with two or more open loans; it opens the form with that lender's line, the total outstanding as the payment and money from outside; an unknown, archived or loan-less lender in the address is ignored). Three stages replace each other in one column: the form (where the money comes from, the payment, the date, the lines, each a plan, a loan, all loans of a bucket, a bucket or `Unallocated` named as on the other screens, only the targets the server would take and none twice; a line to all loans of a bucket is proposed as one row per loan with what it still owes and its share, each share above zero is sent as a loan line, and such a line and one of those loans are never both lines), the proposal (each line with what it asked, what is proposed and why, a table on wide screens and cards on phones, a cap reason as an icon and text; then where the rest goes, one choice per row, no default, only places that are not already a line (never a lender, nor a loan of a lender that is a line), and "Leave it in <source>" when the money comes from a bucket), and the summary (every line as it will be saved, the rest, a prepayment or a limit raise explained in words, the amount taken). The proposal is asked for by a button, never while typing; a changed form needs a new one.
- Navigation from phase 2 (plan 2 C10): the drawer lists Overview, Buckets, Plans, Loans, Reports, Journal and Settings (Investments joins in phase 3). The bottom navigation has five items: Overview, Plans, Journal, Reports and More; More opens a sheet with Buckets, Loans and Settings (and later Investments), and stays highlighted on those pages. As built (plan 2 step 9): the sheet rises from the bottom over the bar and closes on a tap outside it, Escape, choosing an item or tapping More again; More and its item in the sheet are highlighted (and More announced as holding the current page) exactly when the drawer highlights Buckets, Loans or Settings, so a page the drawer highlights nothing for (`/reconcile`, `/allocate`) highlights nothing here either. Every page is a navigation item or is reached from one, which a test checks. Accounts are a tab of Buckets ("Buckets | Accounts"); Reconcile (`/reconcile`) is reached from the Accounts tab and from the Overview. Reports (`/reports`) has one tab per report, the monthly report first.
- Accounts and reconciliation (plan 2 step 5): balances are recorded on one page for the active accounts of one day (a blank line is not recorded, `0,00` is a zero) with a summary that names the accounts left without a balance. `/reconcile` has one card per currency (the two totals, each account with its date or "No balance", the difference with a label, or why it is missing); a currency with no account and nothing in its buckets is not shown. *Resolve with an adjustment* opens the adjustment form with the amount, direction and date fixed from the Api's proposal; only the bucket (savings buckets of that currency and its `Unallocated`) and the note change. From plan 2 step 19 (C22) recorded balances live with their account (before it, the Journal listed them as entries that move no money): each account on the Accounts tab opens its balance history in a dialog (date, balance, note, group; a reversed observation struck through and marked "Reversed" with an icon and a label, as in the Journal; the history does not date the reversal, since the Api gives only its ID), where an effective observation of an active account is reversed with the Journal's confirmation dialog. The Journal shows Budget entries only, no balances.
- Home accounts, purpose and groups (plan 2 C24, step 22): a bucket's action button *Home accounts* opens a dialog with a check box for each active account in its currency (also for `Unallocated`, never for investment buckets; a home account archived since is listed as archived and can only be removed). The account dialog (*Edit*) sets the purpose (Savings by default, or Spending), shown on the Accounts tab as a chip. `/reconcile` keeps each currency's totals and adds an "Unbudgeted" line when it is not zero; each group of linked buckets and accounts is its own block, named by them, with its sides, difference or reason, its unbudgeted money, *Resolve* and, where a balance is missing, *Record balances*. The rest is then a block too (*Not linked*), left out when it has no account and nothing in its buckets; without groups the card is as before. Spending accounts that no bucket names are named as unbudgeted. *Resolve* opens the adjustment form as above (a group's address adds `group=<its first bucket's ID>`), the bucket choice always limited to the part's active savings buckets (the rest also offers `Unallocated` while it is in no group); beside groups the form names the part it settles; with no bucket to choose, it says what to do instead. A caption says that past days use today's home accounts.
- Months are picked, not typed: a date picker in month view, shown in the owner's year-month pattern (the same as month parameters in error texts); an optional month has a switch ("No end", "Until changed").
- Cards for summaries, tables for journals and lists. On mobile a wide table turns into a list of cards instead of scrolling sideways.
- Corner radius 8 px on controls, 12 px on cards. Flat surfaces: elevation only for dialogs and menus.
- Forms: one column, label above the field, validation message under the field, primary action at the bottom right (full width on mobile).

## 9. States and feedback

- Every list has an empty state that says what the area is for and offers the first action.
- Loading uses skeletons for cards and tables, not full-page spinners.
- A rejected operation explains why in plain words (for example "This would make the bucket balance negative") and what to do next. A dialog cannot be closed while it saves (its buttons, Escape and a click outside do nothing), so a refusal is not missed; only leaving the page closes it.
- Destructive or irreversible actions (waive a shortfall, reversal entry, archive) need a confirmation dialog that names the object and the amount. Reversing an entry without an amount (a plan end, a pause, a limit) names the entry by its line and date, and says that no money moves and that a change to a month before the current one is refused.
- A split of one payment (allocation) is written only after a summary of every line and the remainder, as the Api's preview shows them; nothing is computed in the Web app. As built (phase 1b): the summary is the Api's preview of exactly what will be sent, so the proposed amounts are confirmed as they are (no editing; to change them, go back); a line or a share proposed at zero is shown as "Not sent" and left out, because the server takes only amounts above zero; the only arithmetic is on the Api's own figures: leaving the rest in the source sends the payment less the preview's remainder, and the raise below adds the lines to a bucket to what it holds. When the rest goes to a plan above what it asks now the summary says that the excess prepays later months; when it goes to a bucket at its limit the summary asks "Raise the limit to X?"; a refusal on confirm (the figures changed in between) is explained with *Preview again*. A deposit above a bucket's limit asks "Raise the limit to X?" in its summary; declining writes nothing. X is what the bucket holds today (from the Api) plus the deposit, offered only when it is above today's limit; confirming saves the raise and the deposit together. Other entries refused at the limit (a transfer, a borrow) explain why and link to the Buckets screen to change the limit.
- A bulk action on several plans (*Pause plans*, *Resume all*; plan 2 step 11) is a page, not a dialog, with the scope (all plans or one bucket's) in the address, and plans listed under their bucket's name. *Pause plans* lists every plan of the scope: the plans the server would accept ticked, the others unticked and disabled with the reason in words; its summary names every plan that will be paused and every plan left out, with its reason. *Resume all* lists only the pauses that cover the current month and can be resumed, all ticked; its summary names each plan with its pause and the month it pays again from. Nothing is sent before the summary, and nothing in it is computed in the Web app. The write is all or nothing: a refusal says "Nothing was written.", names the refused plan when the Api gives one, and marks its line with an icon and the word "Refused" (never colour alone); the form stays as it was. A failure of the connection does not say that nothing was written (the write may have happened) and lets the owner send the same request again, which writes once.
- Success feedback is a short snackbar; errors stay visible until dismissed.

## 10. Accessibility

- Full keyboard navigation with a visible focus ring.
- Touch targets at least 44 px.
- Text contrast WCAG AA.
- Charts have a text or table alternative for the same numbers.

## 11. Alternatives considered

- **Navy**: primary `#1D4ED8` (dark `#60A5FA`). More conservative, banking feel.
- **Graphite and amber**: dark-first, primary `#F59E0B`. Trading-terminal feel, but amber then conflicts with the warning colour.

Switching theme means changing the tokens in section 3 only.

## 12. Charts and reports

What to show is listed in `docs/ARCHITECTURE.md` section 13. How to show it:

- Line charts for values over time, bars for per-month amounts, a donut or a horizontal stacked bar for allocation (at most eight slices, the rest as "Other").
- Portfolio value and net invested share one chart: value as a solid line in the primary colour, net invested as a dashed neutral line.
- Category colours come from section 4 and stay the same for a bucket or section on every chart.
- The Y axis starts at zero for bars. Line charts may zoom, but then the axis range is clearly labelled.
- Missing data is a visible gap, never a straight line across it.
- Every chart has a period selector where time is involved, a tooltip with exact figures and currency, and a "show as table" switch.
- On mobile a chart takes the full width and its legend moves below it. Paired bars of more than 12 months are too thin there: a phone shows the table instead and says why.
- No decorative charts: each chart answers one question, stated in its title ("Net worth over time").
- Built with MudBlazor's charts (phase 2, plan 2 C8): a missing point is a null with `ConnectNullPoints` off; the palette is section 4's; chart values are for drawing only, and every figure a reader takes (table, tooltip) is formatted from the report's own amounts (the one sum made in the Web app, in decimals, is a grouped slice's; axis ticks are a scale, not figures). A dashed series (net invested, phase 3) is CSS `stroke-dasharray` on that series, with a theme colour.
- As built (plan 2 step 24): `/reports` has the tabs Monthly, Net worth, Plan versus actual, Allocation and Bucket history, with the tab, the period and the bucket in the address. Periods are 6 months, 1, 2 and 5 years, ending at the current month, whose point is "Today". For net worth and bucket history, months before the first data are left out of chart, table and CSV alike; plan versus actual shows the whole period. Lines have a marker on every point. Plan versus actual draws one series at a time, a currency's total or a bucket. Allocation draws the buckets above zero, names those below zero, has one grey slice ("Unallocated", or "Other" from the eighth active bucket on) and no donut when a rate is missing. On phones, bucket history is a row per month that opens to every figure.
- Reports say that they include every correction ("as known today"), and a converted figure shows its rate date or why it is missing.
- CSV export (plan 2 C18): one header row from the resource texts; amounts without grouping, with a currency column, in the owner's decimal separator; `;` between fields when that separator is `,`; dates and months in ISO form; UTF-8 with a BOM.
- Monthly report (`/reports?month=yyyy-MM`, plan 2 step 9): the month is picked (previous and next beside the picker, never after the current month) and always written to the address. Under it the caption "As known on <day>" (and for the current month "<month> so far", from its first day through today, the end point labelled "Today"). Then a card "Net worth in <reporting currency>" with the start, the end and the change: each with its rate date, "No conversion needed", or "Not available" with a warning icon and the reason; the change notes that it includes the movement of the rates. Then one card per currency: net worth at the start and the end (a foreign currency with its converted figure and rate date) and the change with its sign, arrow and colour; every line shown, zeros included, in four groups (income and spending; between buckets; loans, with the parts to and from the outside; opening balances and adjustments); the plans as a table on wide screens and cards on phones, named by their bucket and linked to the plan, with the pause label. A month without anything has an empty state. *Export CSV* downloads one row per figure under one header row (Month, Currency, Item, Bucket, Day, Amount, Amount currency, Rate date, Note), with a gap as an empty amount and its reason in the note, and a last row "As known on".
