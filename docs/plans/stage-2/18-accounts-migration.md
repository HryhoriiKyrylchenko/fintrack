# Step 18. Migration of accounts and balances out of Budget (C)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/18-accounts-migration`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C22](decisions.md#c22), [C23](decisions.md#c23), [C17](decisions.md#c17).
- **Goal:** a database used with stage 2a is moved to the Accounts context once, with a proof by replay. The developer can run it on `fintrack` after a backup.
- **What we do (tests first):**
  - *Project `src/Tools/FinTrack.Tools.Migrate`* (console):
    - verb `accounts-from-budget`; arguments `--database <name>` (required, no default), `--connection` (default: the local replica set), `--apply`, `--backup <folder>`;
    - read by hand, with no command-line package;
    - guard role `Tool` in `ArchitectureRules`: it may reference `MongoDB.Driver`, `Shared.Infrastructure`, and Budget's and Accounts' Infrastructure; no project may reference it.
  - *Per owner* (the owners found in `budget_accounts` and in `budget_journal` entries of type `BalanceObserved`):
    1. Read the set to move as raw BSON.
    2. Check closure, as C23 lists it.
    3. Dry run: print the counts and the checks.
    4. With `--apply`, one transaction: the inserts, the deletes, Budget's head raised by one with its expected version, Accounts' head created at 1.
    5. The proof of C23 (1), comparing before and after.
    - Exit code 0 when everything passed (or there was nothing to do), 1 otherwise.
    - The output names owners and counts, never amounts, names or account IDs.
  - *Note from step 17's review (the migration window):* between steps 17 and 18, `POST /v1/accounts` still succeeds on an unmigrated database and writes `accounts_*`, so `accounts_*` can hold documents for an owner that are not the moved ones. The closure-check refusal must name that case and the way back: restore the backup, or remove the accounts created in the window. (Pinned today by `MigrationWindowFunctionTests`.)
  - *`backup-local.ps1`:* the marker gains `ledgerHeads` (`{ collection, id, version }` for every `*_ledger_heads` document, already read for the consistency check). This is additive, and an older marker is refused by `--apply` with a message.
  - *`scripts/dev/api-fingerprint.ps1 -Out <file> [-Days <file>]` and `-Compare <a> <b>`:*
    - it reads the GET routes of C23 (2) into one canonical JSON;
    - the journal, all pages, without observations and their reversals;
    - reconciliation on every day that has an observation; the "after" run takes those days from the "before" file;
    - monthly reports from the first entry's month to today;
    - rates offline, so both runs convert the same way.
  - *Tests (`tests/FinTrack.Tools.IntegrationTests`):*
    - a seed of stage-2a raw documents for two owners, in the shapes step 3 pinned;
    - the dry run writes nothing;
    - apply moves exactly the set, and the heads are as stated;
    - a second run does nothing;
    - each closure failure (a mixed group, a foreign reference, `accounts_*` not empty) refuses that owner, writes nothing for it, and the other owner still migrates;
    - a backup marker of another database, with other heads or without heads, is refused;
    - a failure inside the transaction leaves both collections as they were.
- **End to end** (`fintrack_e2e_2_step18`):
  1. A git worktree of the last build before the extraction (step 17's Result note) runs the old Api. Seed scenario rows 1 to 10, plus a reversed observation and an archived account. Fingerprint.
  2. Stop the app; `backup-local.ps1` into a temporary folder.
  3. With the new build: dry run, apply with the backup, fingerprint, compare (equal), run again (nothing to do).
  4. Drop the database and the temporary backup.
- **The developer's run on `fintrack`:**
  - Written in GETTING-STARTED as a checklist, and done by the developer, never by an agent: stop the app, back up, fingerprint with the old build (recommended), dry run, apply, fingerprint with the new build, compare.
  - The Result note records the outcome the developer reports (counts and "equal" only).
- **Docs:** ARCHITECTURE 2.2, 2.3, 2.6, 4.2, 4.8, 7, 14 and `.claude/rules/backend.md`: "as planned" → "as built in step 18" for the migration, the `Tool` role and the owner-scoping exception (C23).
- **Done when:** the tests pass; the end-to-end comparison is equal; a second run writes nothing; GETTING-STARTED has the checklist.
- **Depends on:** 17. **Risks:**
  - the fingerprint compares two builds, so any intended difference between them, other than the journal's observations, breaks the comparison. Step 17 keeps every answer's JSON identical for this reason;
  - a worktree build needs its own `local.settings.json` (copy it; never commit it).
- **Agent:** `ledger` (opus).

## Result

- **Built** (by `ledger` on Opus, in two slices, plus the fixes below):
  - `src/Tools/FinTrack.Tools.Migrate` (`Program.cs`, `CommandLine.cs`, `AccountsFromBudget/*`): verb `accounts-from-budget`, `--database` (required), `--connection`, `--apply`, `--backup`. Exit 0 (all passed or nothing to do), 1 (a refusal, a failed check, a refused backup, a missing database, a MongoDB or unexpected fault), 2 (the command line). Per owner: a raw read between two reads of both heads, the closure checks, the dry run, one transaction (inserts, deletes with their counts checked, Budget's head +1 filtered by the version read, Accounts' head at 1), the proof of C23 (1). Test seams `insideTransaction` and `beforeTransaction`.
  - `BackupMarkerCheck`: the marker `fintrack-backup.json` names the same database, has `ledgerHeads`, and they equal the current heads exactly; refusals print counts only.
  - `scripts/backup-local.ps1`: the marker gains `ledgerHeads` (`{ collection, id, version }`, sorted); additive.
  - `scripts/dev/api-fingerprint.ps1` (`-Out [-Days] [-BaseUrl]`, `-Compare`; PowerShell 7.4+).
  - `tests/FinTrack.Tools.IntegrationTests` (55 tests); the `Tool` role in `tests/FinTrack.Shared.Tests/Architecture/` (`ProjectIdentity`, `ArchitectureRules`, 18 new cases); `FinTrack.sln`.
  - Docs: ARCHITECTURE 2.2, 2.3, 4.2, 4.8, 7 (invariants 3 and 12) and 14 ("as built in step 18"; 2.6 has nothing on the migration), README banner, GETTING-STARTED banner and the checklist "Move a stage 2a database (once)", `.claude/rules/backend.md`.
- **Refines the decided block** (each accepted by the review):
  1. Crash case (the target holds exactly the moved documents): nothing inserted, the Budget side deleted, an existing Accounts head kept (created at 1 if missing). An Accounts head with empty `accounts_*` is refused with the window message.
  2. The foreign-reference check scans every UUID at any depth (except `_id`, `ownerId`) in remaining journal entries, buckets and settings: wider than C23, it only refuses more.
  3. Extra refusals: Budget's head missing; moved documents fail strict reading with the Accounts mapping; remaining Budget documents fail strict reading or replay.
  4. The tool creates the ledger collections and indexes through `LedgerIndexInitializer` before the first transaction (apply only, so an apply where every owner is refused still leaves empty `accounts_*` collections, as the Api would); Accounts' `replay_order` index is left to the Api's index runner.
  5. `MigrationCollections.Ledgers()` repeats the `AddBudget`/`AddAccounts` ledger registrations, so the tool's only package is `MongoDB.Driver` (no DI container).
  6. Owners are independent: one owner's refusal or failure does not stop the others; exit 1. A stored document of an owner in an unexpected shape (a duplicate head, a non-UUID `_id`, a head without `version`) refuses that owner with the exception's type name only; a fault outside any owner (the owner listing, the heads read at start) ends the run with exit 1 and the type name.
  7. "Today" for Budget state: the owner settings' time zone and the clock (the UTC date without settings).
  8. Backup check, extra refusals: a `.partial` folder; a marker without the `<folder>/<database>` dump. The database name is compared ordinally. Marker reading ignores unknown elements; `collection` must end in `_ledger_heads`.
  9. A failed proof equality prints "not equal"; an exception prints only its type name.
  10. Fingerprint: reversed observations count as observation days; the first month is over all old entries (observations included) and copied into the after run with `-Days`; `inputs.today` is compared (same day); reconciliation for today is recorded too.
  11. A Budget commit between an owner's read and its commit refuses that owner ("Budget's ledger changed while the tool ran; stop the app and run again"), outcome Refused, exit 1. A hand mutation removing the version filter had survived; `ABudgetCommitAfterTheRead_...` now catches it.
  12. A delete count that differs from the read gets the same refusal (tested by `ADeletionAfterTheRead_...`).
  13. Before each owner's commit, its heads must equal the ones the backup recorded, else Refused ("Budget's ledger was written after the backup; stop the app, back up again and run again"). So a second `--apply` after a successful move needs a new backup (GETTING-STARTED step 5 says so).
  - The third owner-scoping exception also reads every ledger head across owners for the backup check (ARCHITECTURE 2.3 and invariant 12 now say so).
- **Review:** `code-reviewer`, one round: APPROVE WITH NITS, no CRITICAL or MAJOR. Fixed: four MINORs (ARCHITECTURE sections still "as planned"; data faults aborting the run outside the exit codes, now 6; the backup compared with the heads at start only, now 13; the owner-scoping exception wider than written) and the NIT on decision 12's untested guard. Left: a test pinning `MigrationCollections.Ledgers()` against the DI registrations (decision 5 accepted with this drift risk); `Program`'s last catch is not tested (`Main` writes to the console).
- **Verified:**
  - Full suite, Release: 4269 total, 4266 passed, 3 explicit skipped, 0 failed (Tools 55, Shared 618). `dotnet build -c Release` and Debug `--no-incremental`: 0 warnings. LF, no BOM, `git diff --check` clean, non-ASCII counts of the edited docs unchanged.
  - End to end on `fintrack_e2e_2_step18` (`test-writer`): the old Api from a worktree of `ebf28c4` with offline rates; seeded scenario rows 1 to 10 through the Api, four accounts with observations on several days, one reversed observation, one archived account. Before: 4 accounts, 30 Budget entries (12 observations), head 34. `backup-local.ps1` marker with `ledgerHeads`. Dry run: 4 accounts, 12 observations, 1 reversal, all checks passed, nothing written. Refused: `--apply` without `--backup` (2), a folder without a marker, a missing folder, another database's backup, a stale backup (1). Apply: exit 0, every proof check passed; Budget 0 accounts and 17 entries, Accounts 4 accounts and 13 entries, Budget's head 35, Accounts' head 1. Fingerprints of the old and new Apis: `equal`. A second run with a new backup: nothing to move, nothing written. Database, worktree and backups removed.
  - The GETTING-STARTED checklist followed literally; fixed from it: `Copy-Item` in step 1, `-Database` in step 3's backup command, the folder of step 3 named in step 5, and a second `--apply` needing a new backup.
  - Hand mutations: the Budget head's version filter (survived, then caught by the new test of 11); "accounts_* not empty" always passing (1 failed); the backup's heads comparison always accepting (3); apply as the default (1); `Tool` referenceable (5 in Shared.Tests); the comparison of 13 always passing (1).
- **Not verified:** the Accounts page after a migration in the browser (the screenshot tool exited without a file; the Api answers compared equal); CI (runs on the pull request).
- **The developer's run on their database** (20 Dec 2026, the GETTING-STARTED checklist, reported by the developer): 1 owner; dry run exit 0; apply exit 0 with the backup accepted, 3 accounts, 9 observations and 0 reversals moved in one transaction, proof passed; fingerprints of the old and new builds `equal`.
- *Merged as PR #104 (`ab0f167`); CI green on the pull request and on `main` (4269 tests, 3 explicit skipped).*
