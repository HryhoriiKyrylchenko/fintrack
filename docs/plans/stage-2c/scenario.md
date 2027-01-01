# Stage 2c: verification of the whole stage

Used by [step 31](31-e2e-scenario.md) (automated) and [step 33](33-verification.md). All names and amounts are invented. Months are relative: M is the current month, M-1 the one before. The suite's rate stub gives fixed rates, so that every converted figure can be checked by hand: 1 EUR = 4.00 PLN in M-1 and 4.30 PLN in M; 1 EUR = 160 JPY. The stub publishes on every calendar day, weekends included, for all rows, so no figure depends on the calendar; the provider's weekend rule keeps its own tests. Rows 25 and 27 have databases and rates of their own.

## Before the scenario

1. A clean clone in a new folder, `pwsh scripts/check-prereqs.ps1`, `dotnet build -c Release` with 0 warnings, `dotnet test`.
2. `pwsh scripts/run-e2e.ps1` runs the rows below on the published apps, on a database of its own.

## Rows

| # | Do | Expect |
|---|---|---|
| 1 | Start on an empty database and follow the checklist: settings (PLN, `Europe/Warsaw`, `pl-PL`) | Both long lists offer every option. The checklist ticks "Settings" |
| 2 | Accounts `Bank PLN`, `Bank EUR`, `Cash PLN`, `Card PLN` (spending), `Yen` | The checklist ticks "Accounts" |
| 3 | Buckets `Cushion`, `Car`, `Holiday`; an investment bucket `Coins` | Display currency PLN is preselected |
| 4 | Opening balances in M-1: Cushion 10,000.00 PLN in Bank PLN and 1,000.00 EUR in Bank EUR | Cushion shows both amounts and 14,300.00 PLN at today's rate. The checklist is gone |
| 5 | *Contribute* from Plans: plan 500.00 PLN a month on Car from M; pay 500.00 PLN | Back on Plans, "Deposit saved: 500.00 PLN to Car", which closes by itself |
| 6 | *Confirm and add another* with two spends of 10.00 PLN from Cushion | The form is empty after the first; the message has *Overview* |
| 7 | Move 1,000.00 PLN of Cushion from Bank PLN to Cash PLN, fee 5.00 | Cushion is lower by 5.00; Cash PLN has 995.00 |
| 8 | Exchange 430.00 PLN of Cushion to EUR at the suggested rate | 100.00 EUR arrive; the Journal shows both amounts and the rate |
| 9 | Spend 50,000 JPY from Cushion | Refused; *Exchange inside this bucket* is offered |
| 10 | Transfer 200.00 PLN from Cushion to Holiday | It stays in Bank PLN. The Accounts tab lists Cushion, Car and Holiday under Bank PLN; Cushion's card lists Bank PLN, Bank EUR and Cash PLN |
| 11 | A second plan on Holiday, 430.00 PLN a month; pay 100.00 EUR, *keep* | The form says "Counts as 430.00 PLN"; the plan is paid; Holiday holds 100.00 EUR |
| 12 | Pay 50.00 EUR for Car's plan, *convert*, 213.00 PLN arrive | Car has 213.00 PLN more; the plan report shows 50.00 EUR and 213.00 PLN |
| 13 | Borrow 400.00 PLN from Cushion into Holiday; repay with 93.03 EUR from Holiday that count as 400.00 PLN | The loan closes; Cushion holds 93.03 EUR more, and its available PLN does not change with the repayment |
| 14 | A limit of 20,000.00 PLN on Cushion, then a deposit of 2,000.00 EUR | Refused by the limit; a raise is offered; with it the deposit is saved |
| 14b | Borrow 50.00 EUR from Cushion to the outside; a new plan on Car of 300.00 PLN a month from M | An open loan of 50.00 EUR; Car's new plan has 300.00 PLN due |
| 15 | Allocate 200.00 EUR from outside in Bank EUR: the new plan, the EUR loan, the rest to `Unallocated` | 69.77 EUR counting as 300.00 PLN, 50.00 EUR and 80.23 EUR: 200.00 EUR in total. The plan is paid, the loan closes |
| 16 | Reverse the whole allocation | Every figure is as before row 15 |
| 17 | Spend 600.00 PLN from Car, then reverse its deposit of 500.00 PLN | Refused; the message names the spend |
| 18 | Archive Cash PLN | Refused: Cushion has money there. After a move back it works |
| 19 | Record balances: Bank PLN 25.00 above what the buckets have; Card PLN 300.00 | Bank PLN has a difference of 25.00; Card PLN shows 300.00 unbudgeted |
| 20 | Adjust from Reconcile | Back on Reconcile, no difference in Bank PLN |
| 21 | Deposit 1,000.00 PLN into Coins at Bank PLN | Bank PLN's row in Reconcile lists Coins beside Cushion, Car, Holiday and `Unallocated` (25.00 PLN from row 20), each with its amount, and the sum of all |
| 22 | Change Cushion's display currency to EUR, then raise its limit by 1,000.00 in the limit dialog | Only the total changes; the dialog opens in PLN, and the limit and the plans stay in PLN |
| 23 | Monthly report of M, and its CSV | Per currency the lines add up to the change; the effect of rates is shown apart (1,000.00 EUR from 4.00 to 4.30 is 300.00 PLN); the CSV has both amounts |
| 24 | Journal: filter by Bank EUR, reload | The same rows |
| 25 | Stop the rates, on a database without stored ones. A deposit in EUR into a bucket without a limit; 100.00 EUR into a bucket that holds PLN and has a limit in PLN; again 100.00 EUR into it; an exchange in a bucket without a limit, both amounts typed | Saved. The rate is required, and with 4.30 typed it is saved. The form names 4.30 and its date as the last known rate; left empty, it is saved. Saved. Every amount in its own currency is shown, converted totals say why they are missing; the limit shows 200.00 EUR as 860.00 PLN |
| 26 | A yen account: opening balance 10,000 JPY, exchange to EUR | No decimals for yen anywhere |
| 27 | On a database of its own, with rates of its own: 4.00 until the last day of M-1 and 3.80 from the first day of M. Filled through the Api: bucket Reserve with a limit of 20,000.00 PLN and 5,000.00 EUR, both in M-4, and a plan of 500.00 PLN a month from M-3 | M-3 to M-1 asked 0.00. M asks 500.00 PLN, with the rate 3.80 and its date. No shortfall. The plan's row of M-1 and the monthly report of M-1 name the same rate and date. Reserve is worth 19,000.00 of 20,000.00 PLN |
| 28 | In row 27's database, pay the 500.00 PLN | Accepted: 19,500.00 PLN are below the limit. Nothing is due, and M-3 to M-1 are unchanged |

## Checked by tests only, not in the browser

- The race between archiving and an entry (step 13).
- Repeated commands after a lost answer, for every new command.
- A backup, restored and compared (weekly job, step 6).
- Replay gives the same balances, loans and credits whatever the rates are (steps 27 and 27b).
- A month that ends closes with the rate of its last day; a preliminary one settles when the official rate arrives (steps 27 and 27b, the table of E11).

## By hand, step 33

- The exploratory session, and reading GETTING-STARTED along the app.
- The developer's own checks, later: a real phone, keyboard only, a screen reader, a CSV with Polish letters in Excel, a real scheduled backup.
