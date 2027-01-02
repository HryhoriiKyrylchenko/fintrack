# Getting started

How to start using FinTrack next to your spreadsheet (as built up to the end of phase 2: the budget, accounts and reconciliation, and the reports with their charts). Setting up the machine is in [LOCAL-SETUP.md](LOCAL-SETUP.md).

> **A database you used with stage 2a needs a one-time migration before this build.** Accounts and their balances are kept apart from the budget, and a database that still holds balances recorded with stage 2a cannot be read: every budget screen shows an error and saves nothing. Move it once with the checklist in [Move a stage 2a database](#move-a-stage-2a-database-once) before you start the app. Do not create accounts before that: an account created with this build stops the migration for that database until it is removed or the backup is restored. A new, empty database needs nothing.

## Start the app

```
pwsh scripts/check-prereqs.ps1   # is this machine ready?
pwsh scripts/run-local.ps1       # starts everything; Ctrl+C stops it
```

Open http://localhost:5180. The app runs only while the script runs.

## First run

The first screen asks for three settings, prefilled from your browser:

- **Reporting currency** (prefilled from your region when it is offered, otherwise PLN; the list is under [Exchange rates](#exchange-rates)): totals across currencies are shown in it. You can switch it at any time.
- **Time zone**: decides which day is "today", the default date of a new entry and the latest one allowed.
- **Number and date format**: how amounts and dates are written (`1 234,56 PLN` or `PLN 1,234.56`). The texts and the names of months and days stay in English. Changing it later restarts the app.

All three can be changed later under **Settings**, which also has *When money is left over*: what **Allocate a payment** preselects for the rest of a payment (*Ask me each time*, the default, preselects nothing). It only preselects; nothing is saved until you confirm. **Settings → System status** shows whether the app reaches its server and database.

On a wide screen the pages are listed on the left: Overview, Buckets, Plans, Loans, Reports, Journal, Settings. On a phone the bar at the bottom holds Overview, Plans, Journal and Reports; **More** opens the rest (Buckets, Loans, Settings).

## Set up your buckets

On **Buckets**, create one bucket for each purpose you set money aside for (a cushion, a car, a holiday). Each bucket has one currency, which cannot change later. Choose **Investment** for money put into a portfolio: it records what you put in (no market value yet), and spending from it is not possible.

*Edit* on **Buckets** renames a bucket and sets its optional **priority** (1 to 99, 1 comes first; also for Unallocated, which cannot be renamed). Only buckets with a priority take part in *Propose for me* when you allocate a payment.

*Home accounts* on **Buckets** says where a savings bucket's money is: tick one or more (at most 10) of your active accounts in the bucket's currency, also for Unallocated; ticking none clears them. It moves no money. An account you archive later stays listed until you next save the bucket's home accounts, which removes it. Investment buckets have no home accounts.

A bucket you no longer need can be archived on **Buckets** once it is empty, has lent no money that is still owed and has no active plan (end the plan and pay or waive what it still asks first): it disappears from the lists and accepts no entries, but keeps its history. Nothing is archived automatically; a bucket you have emptied stays active. **Show archived** lists archived buckets, and **Unarchive** makes one active again with all its entries (if another bucket has taken its name meanwhile, rename one of them first).

You never create **Unallocated** yourself: there is one per currency for money that has arrived but is not distributed yet, created the first time an entry names it. It cannot be renamed or archived.

## Enter your starting point

Choose a start day, for example the day of your spreadsheet's latest figures. Then, with **Add entry** (on the Overview or the Journal):

1. **Opening balance** for each bucket: what it held on the start day, dated that day. One per bucket; it is not counted as income.
2. From then on, record what happens, on the day it happened:
   - **Deposit**: new money coming in, into a bucket or into Unallocated. Deposits are your income.
   - **Transfer**: money moved between buckets. Between currencies, type the amount that arrived or the rate; the other is shown before you confirm. A fee is part of the amount sent.
   - **Spend**: money that left for good.

Every entry shows a summary before it is saved; nothing is written until you confirm. Dates can be in the past but never after today. A savings bucket can never go below zero on any day, so enter the money before the spending (an entry that would break this is refused and names the day). After *Confirm and save* you are back on the screen where you opened the form; *Confirm and add another* keeps the form open for the next entry.

The **Overview** shows each bucket and the totals; the **Journal** lists every entry.

## Your monthly routine

Once a month, or whenever your bank statement arrives:

1. Record what happened since last time (deposits, spends, transfers, plan payments).
2. **Record balances**: what each bank account and your cash hold, as your bank shows it ([Accounts and bank balances](#accounts-and-bank-balances)).
3. **Reconcile**: compare those balances with your buckets, and settle any difference with an adjustment ([Reconcile](#reconcile)).
4. Read the **monthly report** and compare it with your spreadsheet ([Monthly report](#monthly-report)).

## Contribution plans

A plan asks for a fixed amount for a bucket each month (for example 500,00 PLN a month for the car). Create one on **Plans** with *Create a plan*: the bucket, the amount a month, the first month and, if it has one, the last month. A plan may start in a past month, to catch up with your spreadsheet. A bucket can have several plans.

- **What counts:** a deposit or a transfer into the bucket pays a plan when you choose the plan in the form (*Plan*; by default an entry is one-time and pays no plan). *Contribute* on a plan opens the deposit form with the plan chosen.
- **Due now and shortfall:** every month asks for its amount on its first day. What you have paid settles the oldest month first; what is still open from earlier months is the **shortfall**, carried over until paid or waived. It is never a loan and never changes what a bucket holds. Paying more than is due prepays the next months.
- **Changes:** *Change the amount* (from a month on), *Set the end*, *Pause* (from a month, until a month or until changed; *Shift* moves the plan's end later by the paused months, *Skip* keeps it) and *Change* or *Resume* a pause. A change can start in the current month at the earliest: months that have passed never change.
- **Several plans at once:** *Pause plans* on **Plans** pauses many plans (up to 50) for the same months (all plans, or those of one bucket). It lists every plan, ticked when it can be paused; a plan that cannot (its bucket archived, the plan ended, already paused in some of those months) is shown unticked with the reason. The summary names each plan; all pauses are saved together, or none: if one is refused (for example a month that has passed), nothing is written and the alert names the plan. *Resume all* (shown while a pause covers this month) ends those pauses together, so the plans pay again from this month (from next month for a pause that began this month).
- **Waive:** *Waive* writes off part of a shortfall with a reason, after a confirmation that names the plan and the amount. No money moves. A payment made later does not undo it. A payment dated before the waiver counts first, even if you record it later, so it can make the waiver unnecessary; what is then still open can be waived again.
- The plan's page shows every month with what it asked, what was paid and its state.

## Limits

A bucket can have a limit, the most it should hold (a goal). *Set limit* on **Buckets** sets, changes or removes it, from today. The same dialog takes an optional **Goal date**, the month by which you want to reach the limit: the bucket's card on the Overview then shows how much a month that needs and whether what your plans ask gets there in time. The date changes nothing the plans ask, and it is kept if you remove the limit. Money added beyond the limit (a deposit, a transfer in, a loan into the bucket) is refused; a deposit above it asks "Raise the limit to X?" in its summary, and confirming saves the new limit and the deposit together. Plans of a bucket stop asking for money at its limit, and repayments into a full bucket still work. What a bucket holds counts its money lent out, so a loan does not free space under the limit.

## Split one payment

*Allocate a payment* on the **Overview** splits one payment (from outside, or from a bucket such as Unallocated) across plans, loans and buckets. Add a line for each, then *Preview*: the proposal caps each line at what the plan asks now, what the loan still owes or what the bucket's limit leaves, and asks where the rest goes. The summary shows every entry that will be saved; nothing is written until you confirm, and all its entries are saved together.

*Propose for me* fills in the lines for you: after the lines you entered (empty ones are ignored), it serves the buckets by priority, their plans' missing months, the loans they lent and what their plans ask this month. When buckets of the same priority want more than is left, you put them in order with *Move up* and *Move down* and choose *Use this order*. With a setting under *When money is left over*, as much of the rest as fits there comes preselected; untick it to choose yourself.

A line can also be **All loans of <bucket>**: the payment is shared among that bucket's open loans in proportion to what each still owes, and the proposal shows each loan's share. A loan whose share comes to zero gets nothing and is not saved.

## Loans from your own savings

When you take money from a savings bucket and mean to put it back, record it with **Add entry** as **Borrow**: choose the bucket it comes from and where it goes (another bucket of the same currency, or *Outside the app* when you spend it directly). The bucket's available money falls by the amount until it is repaid; the loan is not income and not a spend.

Pay it back with **Repay a loan** (also from **Loans**, the *Repay* action): choose the loan, where the money comes from (a bucket, or *Outside the app* for new money), and the amount. A repayment can never be more than the loan still owes, which the form shows; it is not income. To pay more at once, use *Split the payment instead*: the loan takes what it owes and you choose where the rest goes. **Loans** lists open loans (paid-back ones with *Show paid-back loans*) with what was borrowed, repaid and is still owed, and each loan's history. *Repayment plan* sets how much you mean to repay each month, from a month on; the loan then shows what is expected by now and whether it is behind. A bucket that has lent money not yet paid back cannot be archived, and a loan with repayments or a repayment plan cannot be reversed until those are.

When an active bucket has two or more open loans, **Loans** offers *Repay all loans of <bucket>*. It opens *Allocate a payment* with money from *Outside the app*, one line for all of that bucket's loans and the total still owed as the amount (change any of them). The payment is shared in proportion to what each loan still owes: 1 000,00 against loans that owe 1 500,00 and 500,00 repays 750,00 and 250,00. Nothing is written until you confirm the summary.

## Correct a balance

When a bucket holds more or less than FinTrack shows (a forgotten fee, a counting error), record an **Adjustment**: the bucket, *Increase* or *Decrease*, the amount, and the reason, which is required. An adjustment is never income, and a decrease never takes a savings bucket below zero.

## Fix a mistake

Entries are never edited or deleted. To correct one, reverse it in the **Journal** (it then counts as if it never happened, on its original date) and add the right entry. A reversal cannot be undone. If reversing an entry would leave a savings bucket below zero on some day (for example a deposit that was spent later), it is refused: reverse the later entry first. The same holds for entries that others refer to (a plan with payments or changes, a loan with repayments): reverse the later ones first. Changes of plans, pauses, limits and repayment plans can be reversed too, unless that would change a month that has passed.

## Overview and Journal

The **Overview** shows, for each bucket, what it holds, the progress to its limit, what its plans ask now and any shortfall, and the money it has lent out; with a goal date, also what a month it needs and when the plans reach the limit. **Needs attention** above the cards lists plan shortfalls, loans behind their repayment plan, and buckets at their limit that still have an active plan (the goal is reached: consider ending the plan).

The **Journal** also lists the changes that move no money (plans, pauses, waivers, limits, repayment plans), marked "No money moved"; the switch *Show entries that move no money* shows or hides them. Recorded account balances are not in the Journal: on the Accounts tab, *Balance history* on an account lists its balances, newest first, and *Reverse* on one that counts cancels it (for an active account only; a reversed balance stays in the list, struck through and marked "Reversed"). After reversing a balance with a wrong figure or date, record the right one. *Show in the Journal* on a plan and *Open in the Journal* on a loan show only its entries.

## Accounts and bank balances

Buckets say what your money is for; **accounts** say where it actually is (a bank account, cash). On **Buckets**, the **Accounts** tab lists them with their latest balance. *New account* asks for a name, a currency, a kind (*Bank account*, *Cash* or *Other*) and a purpose: *Savings* (the default) for money that belongs to your buckets, or *Spending* for day-to-day money. The currency and kind cannot change later; the name and the purpose can (*Edit*).

*Record balances* (on the Accounts tab) has one line per active account and a day, today by default (any past day, never after today). Type what each account holds on that day, as your bank shows it. A blank line records nothing for that account; type 0 for an account that is really empty. The summary lists what will be saved and which accounts get no balance. A recorded balance moves no money: it only says what the account held that day.

An account you have closed can be archived when it has no balance or its latest balance is zero (record 0 first); from then on it drops out of the reconciliation. *Show archived accounts* lists archived ones, and *Unarchive* makes one active again.

## Reconcile

*Reconcile* (on the Accounts tab and the Overview) compares, for each currency, what your savings buckets hold with what your accounts hold on one day (*As of*, today by default). Each account counts with its latest balance on or before that day. Investment buckets are not included, since an account holds their market value, which FinTrack does not track yet.

Each currency shows the buckets' total, the accounts' total, each account's balance and its day, and the **difference**: *Accounts hold more*, *Accounts hold less*, or *Settled*. There is no difference to show when:

- an account has no balance recorded on or before that day: record its balance, or archive the account if it is closed;
- there is no account in that currency yet, or some buckets with money have no account to compare with on that day (check their home accounts).

"The balances are from different days" is only a reminder. A currency with no account and nothing in its buckets is not shown.

**Groups.** Once buckets have home accounts, the currency's totals are followed by one block per group: the buckets and accounts that are linked to each other, compared on their own. Buckets without a home account, and savings accounts that no bucket names, are compared together in the *Not linked* block.

**Unbudgeted** is money on spending accounts beyond what their buckets hold. It is not an error, and it is not part of the difference. A spending account that no bucket names is unbudgeted in full. A group with a spending account shows a difference only when money is missing. If a balance is missing that could add to it (of a spending account that no bucket names, or in a group with a spending account), the unbudgeted figure may not be complete.

**Past days** use today's home accounts and today's account purposes: earlier settings are not kept.

*Resolve with an adjustment* settles a difference with one adjustment dated the day of the reconciliation. The amount and the direction come from the difference and cannot be changed there. Money the accounts hold beyond your buckets goes to Unallocated by default; for money missing, Unallocated is proposed only when it can bear the decrease (on that day and every day after), otherwise you choose the bucket that lost it. The reason is prefilled ("Reconciliation on <day>") and can be changed. Use **Add entry** instead when the difference has a known cause, such as a forgotten spend or deposit.

With groups, each block has its own *Resolve with an adjustment*; the form names the buckets of the block it settles (or *Not linked*), and you can choose only the buckets of that block (the *Not linked* block also offers Unallocated while it is in no group). A group's only bucket is chosen for you when it can bear the adjustment. If no bucket can take the difference, the form says what to do: for example, add the unlinked account to a bucket's home accounts, or unarchive a bucket.

## Monthly report

**Reports** shows one month (*Previous month* and *Next month* move between months; a future month is not offered). For each currency, it shows:

- net worth at the start and at the end of the month, and the change. Net worth is everything the buckets hold, investment buckets at what you put in, without money lent to the outside;
- what moved in the month: income (deposits), spends, transfers in and out, loans opened and repaid (with how much went to or came from outside the app), opening balances, and adjustments up and down;
- each plan's month: what it asked (*Accrued*), what was paid, what was waived, what is carried over, and whether it was paused.

A card above the currencies converts net worth into your reporting currency with the rates of the day at the start and at the end. When no rate is known for one of those days (offline before rates were fetched), that total shows *Not available*; the figures per currency stay complete.

The report is "as known today": entries dated back into a month, and reversals, change its figures. The current month runs from its first day through today.

*Export CSV* saves the month as a file for a spreadsheet: one row per figure, with the month, the currency, the item, the bucket, the day, the amount and its currency, the rate date of a converted figure, and a note. With a comma as your decimal separator (as in `pl-PL`), fields are separated by semicolons, so Excel opens it as columns.

## Charts

The other tabs of **Reports** draw your figures. Each has *Show as table* with the same figures and its own *Export CSV*. For the three over time, choose 6 months, 1, 2 or 5 years; net worth and bucket history start at the first month with data.

- **Net worth:** the total in your reporting currency at the end of each month. A month without an exchange rate is a gap; the table says why and keeps each currency's own amount.
- **Plan versus actual:** what your plans asked and what was paid into them each month, for all plans in a currency or for one bucket. Deposits that are not linked to a plan are not in it. On a phone, periods over a year show the table.
- **Allocation:** how today's money is divided between your buckets. A bucket below zero is listed but not drawn.
- **Bucket history:** one bucket's balance at the end of each month, also from the history button of a bucket on **Buckets**. For an investment bucket it is what you put in, called *Invested*. The table also has the month's money in and out, transfers and loans; on a phone, tap a month to open it.

Each active bucket keeps its colour on the charts and on its Overview card; from the eighth bucket on, buckets are grey.

## Exchange rates

Totals across currencies use daily central-bank reference rates from the free Frankfurter service, fetched at most once a day and kept in the database. Offline, the app uses the newest rates it has and shows their date. Until it has fetched rates once, the total in your reporting currency is left out with an explanation; each currency's total is still shown.

Buckets, accounts and the reporting currency can use 15 currencies: PLN, EUR, USD, AUD, CAD, CHF, CNY, CZK, DKK, GBP, HUF, JPY, NOK, RON and SEK. Amounts in JPY have no decimals. Rates of past days go back to 4 January 1999, for CNY to 13 January 2000; the first report after the update may take a few seconds while the rates of the added currencies are fetched for the days it needs.

If a currency is no longer published one day, your amounts in it stay as they are, and the other currencies' rates are not affected. A total that would have to convert it is left out with an explanation; the app never uses an old rate as if it were a current one.

> **Back up before the first start of this version on your data** ([Backups](#backups)). An older version of the app cannot read a database that holds one of the added currencies or rates fetched by this version, so the backup is the only way back.

## Where your data lives

- In the local MongoDB server, database **`fintrack`**, in the server's data folder (`storage.dbPath` of its configuration; on Windows by default `C:\Program Files\MongoDB\Server\<version>\data`). Nothing is stored in the repository folder.
- All local data belongs to one owner, the ID `FinTrack__LocalOwnerId` in `src/Api/FinTrack.Api/local.settings.json` (created by `run-local.ps1` on first start, ignored by git). **Never change it**: with another ID the app would start empty, as for a new user (the data is still there, under the old ID).

## Backups

`scripts/backup-local.ps1` backs up the database and restores a backup. It uses MongoDB's own tools, which are a separate download: **MongoDB Database Tools** (https://www.mongodb.com/try/download/database-tools; they provide `mongodump` and `mongorestore`). The script finds them on PATH or in `C:\Program Files\MongoDB\Tools\<version>\bin`, where the Windows installer puts them; `-ToolsDirectory` points it to another folder. `pwsh scripts/check-prereqs.ps1` shows whether they are installed.

A backup keeps every document exactly, decimal amounts with their scale, and the indexes. Keep backups on another disk or in your own cloud storage; a backup on the same disk does not survive the disk.

The repository tests the restore every week on invented data: a database is backed up with this script, restored beside it and compared document by document and index by index. That proves the script, not your backups: try restoring one of yours now and then ([Restore](#restore)).

### Back up

Choose a folder outside the repository and create it once, then:

```
pwsh scripts/backup-local.ps1 -Destination "D:\Backups\FinTrack"
```

- Each run writes a new folder named by the local time, for example `D:\Backups\FinTrack\2026-12-06_2130`, and keeps the newest 10 backups of that database (`-Keep 20` keeps 20). Older ones are deleted, but only folders the script made itself (a name like the one above and its `fintrack-backup.json` inside); nothing else in the folder is touched.
- Instead of `-Destination` you can set the environment variable `FINTRACK_BACKUP_DIR` once. Without either, the script stops: it never picks a folder for you. It also refuses a folder that does not exist (a mistyped name or a disconnected drive) and a folder inside the repository.
- The app may be running. The script reads the version every change raises before and after copying, and repeats the copy (at most three times) if anything was saved in between, so a backup never holds half of a change.
- `-Database` backs up another database (default `fintrack`); `-Uri` connects to another server (default `mongodb://localhost:27017/?replicaSet=rs0`).
- Each backup run adds one line to `backup-local.log` in that folder, unless it stopped before reaching the folder (none given, missing, or inside the repository). The exit code is 0 when the backup was made and the old ones removed as asked, and 1 otherwise. If a run was interrupted, the next one names the unfinished `.partial` folder it left, on screen and in its log line; delete that by hand.

### Back up on a schedule

Windows Task Scheduler runs the script for you. In PowerShell (as yourself, not as administrator), with the paths of your machine:

```powershell
$action = New-ScheduledTaskAction -Execute 'pwsh.exe' -Argument '-NoProfile -NonInteractive -File "C:\Path\To\FinTrack\scripts\backup-local.ps1" -Destination "D:\Backups\FinTrack"'
$trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Sunday -At 20:00
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName 'FinTrack backup' -Action $action -Trigger $trigger -Settings $settings
```

- The task runs while you are signed in; `-StartWhenAvailable` runs a missed backup when the computer is next on, and the two battery options let a laptop back up on battery instead of skipping the run or stopping it halfway. `Start-ScheduledTask 'FinTrack backup'` runs it once now.
- Task Scheduler shows the result of the last run (0 is success); `backup-local.log` in the backup folder has one line per run.
- The same in the Task Scheduler window: *Create Task*, trigger *Weekly*; action *Start a program* `pwsh.exe` with the arguments above; on *Settings*, *Run task as soon as possible after a scheduled start is missed*; on *Conditions*, clear *Start the task only if the computer is on AC power*.
- If you move the repository, change the task's path. `Unregister-ScheduledTask 'FinTrack backup'` removes it.
- Never put a password into the task's arguments: Windows keeps them as plain text. The local server needs none.

### Restore

```
pwsh scripts/backup-local.ps1 -Restore "D:\Backups\FinTrack\2026-12-06_2130"
```

- By default the backup is restored **next to** your data, into a new database named after it (here `fintrack_restored_2026-12-06_2130`); your `fintrack` database is not touched and the app can keep running. Look at the old data there (`mongosh`), and correct the live data in the app with ordinary entries (a reversal or an adjustment), or switch the app to the restored database by setting `Mongo__DatabaseName` and restarting it.
- To **replace** a database with the backup, name it: `-TargetDatabase fintrack`. Stop the app first (the script refuses while the Api runs); the script then asks you to type the database name, in a console (it never accepts the name from a pipe or a scheduled task). The database is dropped completely and replaced by the backup's content, so anything saved after the backup is gone.
- Older backups made by hand with `mongodump --db fintrack --out <folder>` restore the same way.

## Move a stage 2a database (once)

A database used with stage 2a keeps its accounts and recorded balances in the budget's collections. The tool `FinTrack.Tools.Migrate` moves them, unchanged, to the accounts' collections, once, and proves that nothing changed: every budget figure and every account balance is compared before and after. Run it yourself; it is never run by the app. The tool and the script below stay in the repository until phase 6.

Checklist (replace `D:\Backups\FinTrack` with your backup folder and `fintrack` with your database if it has another name):

1. **Fingerprint with the old build (recommended).** It records what the app answers today, so you can compare after the move.
   ```
   git worktree add ..\FinTrack-old ebf28c4
   Copy-Item src\Api\FinTrack.Api\local.settings.json ..\FinTrack-old\src\Api\FinTrack.Api\
   ```
   Start the old build from `..\FinTrack-old` with offline rates (both builds must convert the same way), then record its answers from this repository:
   ```
   $env:FxRates__BaseAddress = 'http://127.0.0.1:9/'; $env:FxRates__Timeout = '00:00:02'
   pwsh scripts/run-local.ps1           # in ..\FinTrack-old
   pwsh scripts/dev/api-fingerprint.ps1 -Out D:\Backups\FinTrack\before.json   # here, in a second window
   ```
   The fingerprint only reads. Do steps 1 to 6 on the same day: the comparison includes today's date.
2. **Stop the app** (Ctrl+C in the window of `run-local.ps1`). It must stay stopped until step 5.
3. **Back up** with the current script: `pwsh scripts/backup-local.ps1 -Destination "D:\Backups\FinTrack" -Database fintrack`. Note the folder it prints: step 5 names it. The migration accepts only a backup made by this version of the script, of this database, with nothing saved since.
4. **Dry run** (writes nothing): from the repository root,
   ```
   dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database fintrack
   ```
   It prints, per owner, how many accounts, balances and reversals would move and whether each check passed. If an owner is refused, read the reason. When the Accounts collections "already hold documents of this owner", an account was created with the new build before the move: restore the backup, or remove that account, as the message says.
5. **Apply,** with the folder step 3 printed (the one below is an example):
   ```
   dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database fintrack --apply --backup "D:\Backups\FinTrack\2026-12-20_2130"
   ```
   Each owner is moved in one transaction, then checked. Exit code 0 means every check passed (or there was nothing to move); 1 means a refusal or a failed check (the message says which, and what to do; if a proof check failed after the move, restore the backup with `-TargetDatabase`); 2 means a mistyped command line. A dry run afterwards reports nothing to move. `--apply` again needs a new backup, since the move itself changed the database; it then also reports nothing to move and writes nothing.
6. **Fingerprint with the new build and compare:** start this build with the same offline rates, then
   ```
   pwsh scripts/dev/api-fingerprint.ps1 -Out D:\Backups\FinTrack\after.json -Days D:\Backups\FinTrack\before.json
   pwsh scripts/dev/api-fingerprint.ps1 -Compare D:\Backups\FinTrack\before.json D:\Backups\FinTrack\after.json
   ```
   `equal` means every answer is the same, apart from the balances that left the journal (they are on the Accounts tab now). Then restart the app normally, without the offline rates, and remove the old build: `git worktree remove ..\FinTrack-old`.

The tool's output names owners and counts only, never amounts, names or account IDs. The fingerprint files hold your figures: keep them with your backups, not in the repository.

## Not there yet

Everything above is built (phases 1 and 2). Not yet: crypto and stock portfolios (phases 3 and 4); account transactions, spending categories and imports from banks and exchanges (phase 5); a login, and use from another device (phase 6); interest on loans and loans between currencies (later). See [ARCHITECTURE.md](ARCHITECTURE.md), section 8. Keep your spreadsheet running alongside and compare the two for a while.
