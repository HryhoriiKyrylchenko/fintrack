# FinTrack

A personal finance tracker for planning savings and tracking investments. Money is split into buckets (emergency cushion, car, vacation, investments), each with contribution plans, limits and self-loans. Investment buckets track crypto first, then stocks and ETFs.

FinTrack runs entirely on your own machine. The cloud deployment is optional.

> **Status:** phases 1 and 2 (the budget) are complete. Built so far: buckets in 15 currencies, opening balances, deposits, spends, transfers (also between currencies), corrections by reversal and adjustment; monthly contribution plans with carry-over of shortfalls, pauses and waivers; bucket limits and goals with a date; loans from your own savings with repayment plans; splitting one payment across plans, loans and buckets, by hand or proposed by priority; accounts, home accounts and reconciliation with your bank balances; a monthly report and charts with CSV export; and a backup script. It is meant to be used next to your existing spreadsheet for now. Next is a stage that reviews the main functions of the budget; after it comes phase 3, a crypto portfolio. See [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md).

> **Upgrading from stage 2a:** accounts and their balances now live in their own part of the app. A database used with stage 2a needs a one-time migration before it is used with this build; do not create accounts with it before that (that stops the migration for that database). The checklist is in [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md#move-a-stage-2a-database-once).

## Principles

- **Your data stays yours.** Everything is stored in your own database. The app only calls the internet for exchange rates (and, from phase 3, asset prices).
- **History is never lost.** Every operation is written to an append-only journal; mistakes are fixed by reversal entries, not by editing.
- **Manual first.** You enter your data yourself. Read-only imports from exchanges and brokers are planned.
- **Free to run.** Local use costs nothing; the cloud version is designed to stay within free tiers.

## Features

Built:

- Buckets in any currency, totals in a reporting currency of your choice
- Monthly contribution plans with carry-over of shortfalls, pauses and limits
- Goals with a date: what a month they need, and when your plans get there
- Self-loans between buckets with repayment plans
- Splitting one payment across plans, loans and buckets, with a proposal you confirm; repaying all loans of a bucket in proportion
- Automatic allocation by the priority of your buckets; it only proposes
- Accounts, home accounts and reconciliation with your bank balances
- A monthly report per currency with CSV export
- Charts: net worth over time, plan versus actual, allocation, bucket history, each with a table
- Pausing and resuming several plans at once
- Backups of the local database with a script

Planned:

- Crypto portfolio: sections (core, active, reserve), positions, average price, profit and loss, target levels
- Stocks and ETFs
- Portfolio charts: value versus amount invested
- Later: read-only imports, AI-assisted analysis of your own portfolio

The full specification is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). UI rules are in [docs/DESIGN.md](docs/DESIGN.md).

## Tech stack

.NET 10, Azure Functions (isolated worker), Blazor WebAssembly with MudBlazor, MongoDB.

## Running locally

Prerequisites:

- .NET 10 SDK
- Azure Functions Core Tools
- MongoDB Community 8.0 or later, running as a single-node replica set
- Node.js and Azurite (Azure Storage emulator)

Setup instructions are in [docs/LOCAL-SETUP.md](docs/LOCAL-SETUP.md). Docker is optional (`docker-compose.yml`).

Then, from the repository folder (PowerShell 7.2 or later):

```
pwsh scripts/check-prereqs.ps1   # is this machine ready?
pwsh scripts/run-local.ps1       # starts Azurite, the Api and the Web app; Ctrl+C stops all
```

Open http://localhost:5180. The first run asks for your reporting currency, time zone and number format; [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md) explains how to start, where the data lives and how to back it up with `scripts/backup-local.ps1`. **Settings → System status** shows whether the Api and the database answer.

Keep your database and backups outside the repository folder.

## Disclaimer

FinTrack is a tracking and planning tool. Nothing it shows is financial, investment or tax advice. Prices and exchange rates come from third-party sources and may be delayed or wrong. Use at your own risk.

## Contributing

Bug reports and ideas are welcome as issues. Pull requests are not accepted yet.

## License

Copyright (C) 2026 Hryhorii Kyrylchenko

FinTrack is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License as published by the Free Software Foundation, version 3. See [LICENSE](LICENSE).

In short: you may use, study, modify and share it. If you run a modified version as a service for other people, you must make your modified source code available to them under the same license.
