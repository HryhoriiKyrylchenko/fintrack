# Getting started

How to start using FinTrack next to your spreadsheet (as built through phase 1b, the Budget core). Setting up the machine is in [LOCAL-SETUP.md](LOCAL-SETUP.md).

## Start the app

```
pwsh scripts/check-prereqs.ps1   # is this machine ready?
pwsh scripts/run-local.ps1       # starts everything; Ctrl+C stops it
```

Open http://localhost:5180. The app runs only while the script runs.

## First run

The first screen asks for three settings, prefilled from your browser:

- **Reporting currency** (PLN, EUR or USD): totals across currencies are shown in it. You can switch it at any time.
- **Time zone**: decides which day is "today", the default date of a new entry and the latest one allowed.
- **Number and date format**: how amounts and dates are written (`1 234,56 PLN` or `PLN 1,234.56`). The texts stay in English. Changing it later restarts the app.

All three can be changed later under **Settings**. **Settings → System status** shows whether the app reaches its server and database.

## Set up your buckets

On **Buckets**, create one bucket for each purpose you set money aside for (a cushion, a car, a holiday). Each bucket has one currency, which cannot change later. Choose **Investment** for money put into a portfolio: it records what you put in (no market value yet), and spending from it is not possible.

A bucket you no longer need can be archived on **Buckets** once it is empty, has lent no money that is still owed and has no active plan (end the plan and pay or waive what it still asks first): it disappears from the lists and accepts no entries, but keeps its history. Nothing is archived automatically; a bucket you have emptied stays active. **Show archived** lists archived buckets, and **Unarchive** makes one active again with all its entries (if another bucket has taken its name meanwhile, rename one of them first).

You never create **Unallocated** yourself: there is one per currency for money that has arrived but is not distributed yet, created the first time an entry names it. It cannot be renamed or archived.

## Enter your starting point

Choose a start day, for example the day of your spreadsheet's latest figures. Then, with **Add entry** (on the Overview or the Journal):

1. **Opening balance** for each bucket: what it held on the start day, dated that day. One per bucket; it is not counted as income.
2. From then on, record what happens, on the day it happened:
   - **Deposit**: new money coming in, into a bucket or into Unallocated. Deposits are your income.
   - **Transfer**: money moved between buckets. Between currencies, type the amount that arrived or the rate; the other is shown before you confirm. A fee is part of the amount sent.
   - **Spend**: money that left for good.

Every entry shows a summary before it is saved; nothing is written until you confirm. Dates can be in the past but never after today. A savings bucket can never go below zero on any day, so enter the money before the spending (an entry that would break this is refused and names the day).

The **Overview** shows each bucket and the totals; the **Journal** lists every entry.

## Contribution plans

A plan asks for a fixed amount for a bucket each month (for example 500,00 PLN a month for the car). Create one on **Plans** with *Create a plan*: the bucket, the amount a month, the first month and, if it has one, the last month. A plan may start in a past month, to catch up with your spreadsheet. A bucket can have several plans.

- **What counts:** a deposit or a transfer into the bucket pays a plan when you choose the plan in the form (*Plan*; by default an entry is one-time and pays no plan). *Contribute* on a plan opens the deposit form with the plan chosen.
- **Due now and shortfall:** every month asks for its amount on its first day. What you have paid settles the oldest month first; what is still open from earlier months is the **shortfall**, carried over until paid or waived. It is never a loan and never changes what a bucket holds. Paying more than is due prepays the next months.
- **Changes:** *Change the amount* (from a month on), *Set the end*, *Pause* (from a month, until a month or until changed; *Shift* moves the plan's end later by the paused months, *Skip* keeps it) and *Change* or *Resume* a pause. A change can start in the current month at the earliest: months that have passed never change.
- **Waive:** *Waive* writes off part of a shortfall with a reason, after a confirmation that names the plan and the amount. No money moves.
- The plan's page shows every month with what it asked, what was paid and its state.

## Limits

A bucket can have a limit, the most it should hold (a goal). *Set limit* on **Buckets** sets, changes or removes it, from today. Money added beyond the limit (a deposit, a transfer in, a loan into the bucket) is refused; a deposit above it asks "Raise the limit to X?" in its summary, and confirming saves the new limit and the deposit together. Plans of a bucket stop asking for money at its limit, and repayments into a full bucket still work. What a bucket holds counts its money lent out, so a loan does not free space under the limit.

## Split one payment

*Allocate a payment* on the **Overview** splits one payment (from outside, or from a bucket such as Unallocated) across plans, loans and buckets. Add a line for each, then *Preview*: the proposal caps each line at what the plan asks now, what the loan still owes or what the bucket's limit leaves, and asks where the rest goes. The summary shows every entry that will be saved; nothing is written until you confirm, and all its entries are saved together.

## Loans from your own savings

When you take money from a savings bucket and mean to put it back, record it with **Add entry** as **Borrow**: choose the bucket it comes from and where it goes (another bucket of the same currency, or *Outside the app* when you spend it directly). The bucket's available money falls by the amount until it is repaid; the loan is not income and not a spend.

Pay it back with **Repay a loan** (also from **Loans**, the *Repay* action): choose the loan, where the money comes from (a bucket, or *Outside the app* for new money), and the amount. A repayment can never be more than the loan still owes, which the form shows; it is not income. To pay more at once, use *Split the payment instead*: the loan takes what it owes and you choose where the rest goes. **Loans** lists open loans (paid-back ones with *Show paid-back loans*) with what was borrowed, repaid and is still owed, and each loan's history. *Repayment plan* sets how much you mean to repay each month, from a month on; the loan then shows what is expected by now and whether it is behind. A bucket that has lent money not yet paid back cannot be archived, and a loan with repayments or a repayment plan cannot be reversed until those are.

## Correct a balance

When a bucket holds more or less than FinTrack shows (a forgotten fee, a counting error), record an **Adjustment**: the bucket, *Increase* or *Decrease*, the amount, and the reason, which is required. An adjustment is never income, and a decrease never takes a savings bucket below zero.

## Fix a mistake

Entries are never edited or deleted. To correct one, reverse it in the **Journal** (it then counts as if it never happened, on its original date) and add the right entry. A reversal cannot be undone. If reversing an entry would leave a savings bucket below zero on some day (for example a deposit that was spent later), it is refused: reverse the later entry first. The same holds for entries that others refer to (a plan with payments or changes, a loan with repayments): reverse the later ones first. Changes of plans, pauses, limits and repayment plans can be reversed too, unless that would change a month that has passed.

## Overview and Journal

The **Overview** shows, for each bucket, what it holds, the progress to its limit, what its plans ask now and any shortfall, and the money it has lent out. **Needs attention** above the cards lists plan shortfalls, loans behind their repayment plan, and buckets at their limit that still have an active plan (the goal is reached: consider ending the plan).

The **Journal** also lists the changes that move no money (plans, pauses, waivers, limits, repayment plans), marked "No money moved"; a switch hides them. *Show in the Journal* on a plan and *Open in the Journal* on a loan show only its entries.

## Exchange rates

Totals across currencies use daily central-bank reference rates from the free Frankfurter service, fetched at most once a day and kept in the database. Offline, the app uses the newest rates it has and shows their date. Until it has fetched rates once, the total in your reporting currency is left out with an explanation; each currency's total is still shown.

## Where your data lives

- In the local MongoDB server, database **`fintrack`**, in the server's data folder (`storage.dbPath` of its configuration; on Windows by default `C:\Program Files\MongoDB\Server\<version>\data`). Nothing is stored in the repository folder.
- All local data belongs to one owner, the ID `FinTrack__LocalOwnerId` in `src/Api/FinTrack.Api/local.settings.json` (created by `run-local.ps1` on first start, ignored by git). **Never change it**: with another ID the app would start empty, as for a new user (the data is still there, under the old ID).

## Backups

`scripts/backup-local.ps1` backs up the database and restores a backup. It uses MongoDB's own tools, which are a separate download: **MongoDB Database Tools** (https://www.mongodb.com/try/download/database-tools; they provide `mongodump` and `mongorestore`). The script finds them on PATH or in `C:\Program Files\MongoDB\Tools\<version>\bin`, where the Windows installer puts them; `-ToolsDirectory` points it to another folder. `pwsh scripts/check-prereqs.ps1` shows whether they are installed.

A backup keeps every document exactly, decimal amounts with their scale, and the indexes. Keep backups on another disk or in your own cloud storage; a backup on the same disk does not survive the disk.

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

## Not there yet

Everything above is built (phases 1a and 1b, and the backup script of phase 2). Not yet: accounts and reconciliation with your bank balances, automatic splitting of a payment, pausing all plans at once, goals with a date, reports and charts (phase 2); interest on loans and loans between currencies (later); crypto and stock portfolios (from phase 3). See [ARCHITECTURE.md](ARCHITECTURE.md), section 8. Keep your spreadsheet running alongside and compare the two for a while.
