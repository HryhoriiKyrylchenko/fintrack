---
paths:
  - "src/Web/**"
  - "tests/FinTrack.Web.Tests/**"
---

# Web conventions

Binding with `CLAUDE.md` for everything in `src/Web/FinTrack.Web`. Visual rules (theme tokens, layout, states, charts) are in `docs/DESIGN.md`; read the sections the screen touches (6 numbers, 8 layout, 9 states, 12 charts).

- UI text: English only for now, but every user-facing string comes from resource files (`IStringLocalizer`); no hard-coded or concatenated strings.
- Format numbers, dates and money by the user's locale setting: it is the app's `CurrentCulture` (applied in `Program.cs` before the first render), so format with the current culture. Month and day names come from the app's language instead (`OwnerCulture`), so a culture made for the UI comes from `OwnerCulture.For`, not from `CultureInfo.GetCultureInfo`. Show instants in the owner's time zone (`OwnerDate.LocalTime`), and take "today" from `OwnerDate.Today`.
- Money in the Web app: show it only through `MoneyFormatter` or the `Amount` component (ISO code, currency precision, real minus sign), and read typed amounts only through `MoneyInput.Parse` (strict, never rounds).
- Show errors with `ErrorAlert` / `SharedResource.ErrorText(localizer, ErrorInfo, culture)`; a code with parameters may add an `Error.<code>.WithParams` template next to its plain text.
- Shared pieces (`Amount`, `ErrorAlert`, `EmptyState`, `CardSkeletons`, `TableSkeleton`) live in `src/Web/FinTrack.Web/Shared`.
- Structure: one folder per area (`Accounts`, `Allocations`, `Buckets`, `Entries`, `Journal`, `Loans`, `Overview`, `Plans`, `Reconcile`, `Reports`, `Settings`) holding its Api client over `ApiClient` and its plain view and form models, tested in `FinTrack.Web.Tests`; routable pages in `Pages/`. Razor files stay thin: binding, layout and calls into those classes.
- Navigation from phase 2 (C10): the drawer lists every page; the bottom navigation has five items (Overview, Plans, Journal, Reports, More), More holding Buckets, Loans and Settings; Accounts are a tab of Buckets. A new page is a navigation item (`Layout/NavigationItems`) or is added to the `LinkedPages` list of `NavigationItemsTests` with the page that links to it, so every page stays reachable on phones (plan 2 step 9).
- Charts are MudBlazor's (no chart library, C8), drawn through `MonthLineChart`, `MonthBarChart` and `ChartPointTooltip` (the default tooltip shows the raw double). Values become `double` only for drawing; the words come from `ChartText`. Each chart has a table and CSV of the same points (C18, built from the DTO's figures).
- Bucket colours come only from `CategoryColours`, asked by bucket ID (creation order of the active user buckets, C11).
- A component that loads ignores an answer that is not its latest load's, and raises no callback after it is disposed (plan 2 step 24).
- A form checks the server's rules before sending, with the server's error codes where they exist (`input.*` codes otherwise), and generates one client ID per form so a double submit writes once.
- A page that swaps its content in place (a form for its summary and back) uses `Shared/PageHeading` and raises its `FocusRequest` with the swap: the pressed button is gone, and without it the focus falls to the body (plan 2 step 33).
- A refused save leaves the focus on its explanation (plan 2c E27): the page keeps one `Shared/ErrorFocus`, calls `Ask()` on the refusal and passes it as `Focus` to the alert (`ErrorAlert`, `RefusalAlert`, or a `Shared/ErrorFocusTarget` around another); the alert of a failed load gets none.
- An address of *Add entry*, *Allocate* or *Record balances* is a `FormLink`, used through `.From(start)`, so that the form knows where to return; `ReturnAddress` decides what counts as a start, and a new page joins its `Pages` list. A message after saving one of these forms, and every message with a button, goes through `SavedMessage` (plan 2c step 8; `FormGuardTests`).
- A component parameter of type `string` takes an attribute without `@` as literal text, so an expression there needs `@` (found in step 16).
- Colours only from the theme tokens (`Theme/FinTrackTheme.cs`; `var(--mud-palette-...)` in CSS), never hard-coded in components (`docs/DESIGN.md`).
