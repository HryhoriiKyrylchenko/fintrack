# Phase 2 verification and scenario

Steps cite this file's rows as "scenario row N". Index: [../stage-2-plan.md](../stage-2-plan.md).

1. Clean clone, then `pwsh scripts/check-prereqs.ps1`, `dotnet build -c Release`, `dotnet test`.
2. `pwsh scripts/run-local.ps1` on an empty throwaway database, then the scenario below through the UI only. M is the month of the run, M-1 and M-2 the two before it. Locale `pl-PL`, time zone `Europe/Warsaw`, reporting currency PLN. All amounts are invented. Rows 1 to 11 are stage 2a's (step 14); rows 19 to 21 are the Accounts block's (steps 21 and 22), run after row 18. The figures below are for step 33's full run. Steps 21 and 22 come before stage 2b, so they run rows 19 to 21 right after row 11, in the variant written in step 22's file (row 19 without new balances). From step 32c (C29), its end-to-end test runs these rows and item 3 through the UI, and step 33 does by hand only what it cannot. Until then, and whenever the suite cannot be used, they are run by hand. A change to a row changes that test too.

| # | Action in the UI | Expected |
|---|---|---|
| 1 | Buckets Cushion (PLN), Car (PLN), Holiday (EUR), savings; accounts Main (Bank, PLN), Cash (Cash, PLN), Euro (Bank, EUR), Spare (Bank, PLN) | three buckets, four accounts |
| 2 | Opening balances on the 1st of M-2: Cushion 10 000,00 PLN, Car 2 000,00 PLN, Holiday 500,00 EUR | saved |
| 3 | M-2: deposit 3 000,00 to Cushion (10th), spend 1 200,00 from Cushion (20th); plans Car 500,00 PLN and Holiday 100,00 EUR from M-2; deposit 500,00 to Car with its plan (15th); M-1: deposit 300,00 to Car with its plan (15th) | Car due 700,00 (shortfall 200,00) |
| 4 | Monthly report M-2 | PLN: income 3 500,00, opening balances 12 000,00, spends 1 200,00; Car accrued 500,00, contributed 500,00, carried 0,00; net worth 0,00 to 14 300,00. EUR: opening 500,00, Holiday accrued 100,00, carried 100,00 |
| 5 | Borrow 1 500,00 PLN from Cushion to outside on the 10th of M-1; monthly report M-1 | PLN: income 300,00, loans opened 1 500,00, Car carried 200,00, net worth 14 300,00 to 13 100,00 (change -1 200,00); EUR Holiday carried 200,00 |
| 6 | *Pause plans*, all, from M-1, Skip | refused: `plan.past_period_changed` naming M-1 and the plan; nothing written. From M to M, Skip: two entries in one group; Car and Holiday "Skipped" in M |
| 7 | Borrow 500,00 from Cushion to outside in M; *Repay all loans of Cushion* 1 000,00 from outside | proposal 750,00 and 250,00; confirmed: outstanding 750,00 and 250,00, Cushion available 10 800,00 |
| 8 | Record balances today: Main 12 580,00, Cash 1 000,00, Euro 505,00 (Spare none) | PLN reconciliation: no difference, "Spare has no balance"; EUR: buckets 500,00, accounts 505,00, difference +5,00 |
| 9 | Archive Spare; reconcile again | PLN: buckets 13 600,00, accounts 13 580,00, difference -20,00, a decrease of 20,00 proposed with no bucket preselected (Unallocated (PLN) holds nothing) |
| 10 | Resolve PLN with a decrease of Cushion 20,00 (note prefilled); resolve EUR with the proposed increase of Unallocated (EUR) 5,00 | both differences 0,00; Unallocated (EUR) created with 5,00 |
| 11 | Monthly report M; export CSV | PLN: income 0,00, adjustments down 20,00 (apart), loans opened 500,00, repaid 1 000,00, Car accrued 0,00 (skipped), carried 200,00, net worth 13 100,00 to 13 580,00 (+480,00); EUR adjustment up 5,00. The CSV opens as columns with the same figures |
| 12 | Net worth over time, M-2 to M | PLN 14 300,00, 13 100,00, 13 580,00; EUR 500,00, 500,00, 505,00; converted points = PLN + EUR at each month end's rate, rate date shown (on or before the month end); the table has the same figures |
| 13 | Plan versus actual, Car | M-2 500,00 / 500,00; M-1 500,00 / 300,00; M 0,00 / 0,00 |
| 14 | Bucket history, Car | 2 500,00, 2 800,00, 2 800,00 |
| 15 | Allocation | Cushion 10 780,00 PLN, Car 2 800,00 PLN, Holiday and Unallocated (EUR) converted; shares sum to 100 % (rounded display), colours as on every chart, Unallocated grey |
| 16 | Car limit 5 000,00 (today), goal M+10 | required 200,00 a month; forecast M+4 (2 800,00 + due 200,00 + 4 x 500,00) |
| 17 | Priorities Car 1, Cushion 2; *Propose for me* 1 000,00 PLN from outside | Car plan 200,00 (shortfall), loan of M-1 750,00, loan of M 50,00; remainder 0,00; confirmed: three entries in one group |
| 18 | Cushion's priority set to 1; *Propose for me* 100,00 PLN from outside | Cushion's loan 100,00 (a debt goes before dues at equal priority); not written (cancelled). The "ask" case is covered by the property tests of step 28 |
| 19 | Record balances today: Main 13 580,00, Cash 1 000,00; reconcile. Then Cash purpose *Spending*; Cushion and Car home account Main; reconcile again | First: PLN difference 0,00. Then PLN: group {Cushion, Car / Main}: buckets 14 580,00, accounts 13 580,00, difference -1 000,00, no bucket preselected (two buckets, no Unallocated (PLN) exists); Cash unbudgeted 1 000,00; row difference -1 000,00, unbudgeted 1 000,00 |
| 20 | Car's home accounts Main and Cash; reconcile | PLN: one group {Cushion, Car / Main, Cash} with a spending account: accounts 14 580,00, buckets 14 580,00, difference 0,00, unbudgeted 0,00 (the page then shows no "Unbudgeted" line) |
| 21 | Holiday's home account Euro; reconcile; then Unallocated (EUR) home account Euro; reconcile; reconcile on the last day of M-1 | EUR first: group {Holiday / Euro} difference +5,00, and the rest Unallocated (EUR) 5,00 with no account (`reconciliation.no_accounts`), so the EUR row has no total difference. Then one group {Holiday, Unallocated (EUR) / Euro}, difference 0,00. On M-1's last day today's home accounts apply (caption shown) |
| - | Overview | Cushion available 11 580,00 (net contributed 11 780,00, shown in the bucket history; lent out 200,00 in 1 loan); Car 3 000,00, due 0,00 (no "Due by plans" line), goal line; Unallocated (EUR) 5,00; PLN total 14 580,00 |
| - | Journal | every accepted action, nothing from refused rows, no recorded balance (C22); the type filter hides definition entries on the server |
| - | Accounts tab | Main's history: 12 580,00 (row 8) and 13 580,00 (row 19); Spare archived, no history; Cash two observations of 1 000,00 (rows 8 and 19), Euro one; Cash shown as Spending |

3. Offline: with the Api stopped, delete the stored rate sets of M-1's end from the throwaway database, then restart with `FxRates__BaseAddress=http://127.0.0.1:9/`. Net worth shows M-1's converted point as a gap with "rate unavailable" while the per-currency points stay; the monthly report of M-1 shows the currency sections and the converted summary's reason; the current total uses the newest stored rate with its date. Not possible before M's first business day: the newest rate is then the one of M-1's end.
4. Push a branch: GitHub Actions green.
