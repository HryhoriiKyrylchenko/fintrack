# Step 6. Weekly: restore a backup, longer random histories (M)

Status: done. Branch: `stage-2c/06-ci-weekly`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E25](decisions.md#e25), [E27](decisions.md#e27).

- **Agent:** `backend-implementer`
- **Depends on:** 5
- **Goal:** the backup is proven by a restore every week, and the random histories run for minutes.

## What we do

1. **Restore test.** `scripts/dev/test-backup.ps1`: fill a throwaway database `fintrack_e2e_backup_<time>` with invented documents of every collection (through a run of the Api's integration fixture or the end-to-end seed; the step chooses the shorter way), back it up with `backup-local.ps1`, restore it side by side, and compare both: the same collections, the same documents byte for byte (raw BSON, by `_id`), the same indexes. Then drop both. It refuses any other database name.
2. `backup-local.ps1` on Linux: fix only what stops it (tool lookup, paths). The behaviour on Windows stays.
3. `scheduled.yml`: the job *Backup and restore*, with the MongoDB Database Tools and mongosh installed on the runner; it joins `needs` of the last job.
4. `scheduled.yml`: the job *Random histories*: `BudgetModelTests`, `AccountsModelTests` and the property tests of Budget with `CsCheck_Time` of 180 seconds. First check that `CsCheck_Time` wins over a test's own `iter`. A failure prints the seed.
5. Read the weekly run of 4 Jan 2027 ("Tests on the newest MongoDB"): if its container exited again, find the cause; if it passed, note it. If this step runs earlier, the note goes to step 33.
6. `docs/CONVENTIONS.md` and GETTING-STARTED ("Backups"): that the restore is tested weekly.

## The self-test covers

- `bash-guard.mjs` lets `test-backup.ps1` run and still blocks the real database for the same tools.

## Done when

- `pwsh scripts/dev/test-backup.ps1` passes locally, and fails when one document or one index of the restored copy is changed by hand (both tried, quoted).
- `gh workflow run scheduled.yml --ref <branch>` shows both new jobs green.
- No `fintrack_e2e_backup_*` database is left.

## Decided during the step

- The database is filled by the Api's integration tests (`ApiFixture` with `FINTRACK_BACKUP_SEED_DATABASE`), not by the end-to-end seed: shorter, and the app's own code makes the collections and indexes. No test there leaves documents in the two outboxes, the two collections of handled events or the two `ref_` collections, so the script adds three invented documents to each. They have the BSON types of the app, not its shapes.
- *Random histories* runs five whole test projects (Budget.Domain, Budget.Application, Budget.Infrastructure, Accounts.Domain, Accounts.Application) without a class filter: a new property is included by itself, and the other tests run once. Properties run side by side, so each gets 180 seconds of wall clock and a share of the cores.
- The MongoDB tools on the runner are pinned by version and SHA-256 and updated by hand; Dependabot does not see them. The job names `ubuntu-24.04`, because the Database Tools are built per Ubuntu release. The mongosh archive also holds MongoDB's crypt library under its own licence; it is used on the runner only, never shipped and no dependency of the app.
- `-ChangeRestored Document|Index` is part of the script: the way to show that the comparison can fail.
- Added to the step: `step-context.mjs` counted the end-to-end job's tests in the merge note since step 5; it reads *Build and test* only.
- Item 2: reading `backup-local.ps1` found nothing that stops it on Linux, so it is unchanged. The run of the workflow on the branch confirmed it.
- Item 5: the run of 4 Jan 2027 has not happened yet (the step ran on 1 Jan); step 33, item 7, has the note.

## Result

- **Built:**
  - `scripts/dev/test-backup.ps1`: fills `fintrack_e2e_backup_<time>`, backs it up with `backup-local.ps1`, restores it beside it, compares raw BSON by `_id`, index definitions and collection options, and drops both. `backup-local.ps1` is unchanged.
  - `scheduled.yml`: the jobs *Backup and restore* and *Random histories* (five projects), both in `needs` of the last job.
  - `step-context.mjs`: the merge note counts *Build and test* only. Five new cases for `bash-guard.mjs`, which is unchanged.
  - Docs: CONVENTIONS, GETTING-STARTED ("Backups"), `.claude/rules/tests.md`.
- **`CsCheck_Time` wins over `iter`:** read in the source of CsCheck 5.0.2 and tried: a property with `iter: 10` ran 10 samples without the variable and 99 210 679 with `CsCheck_Time=3`. A property made to fail printed its seed in the log.
- **Found in review:** round 1 CHANGES REQUIRED: *Random histories* lacked Budget.Infrastructure (`JournalPagePropertyTests`), and the comparison would have passed on nothing if mongosh ever stopped returning raw bytes; it throws now. Round 2 APPROVE.
- **Verified locally:** `test-backup.ps1` ends with 0 and "Equal: 13 collections, 841 documents, 26 indexes compared."
  - With one document of the copy changed: exit 1, "budget_journal document with _id (base64) ...: differs", 1 difference.
  - With one index changed: exit 1, "budget_settings index ownerId_unique: differs", 1 difference.
  - Also exit 1: a name that is not `fintrack_e2e_backup_*`, a database that exists already, a wrong list of collections, a read without raw bytes, and one key for every document.
  - No `fintrack_e2e_backup_*` database was left.
- **Verified on GitHub:** `scheduled.yml` by hand on the branch (run 53181494184, `03cb9dc`), every job green except the last one, which skips on a branch. Only a comment of the workflow changed afterwards.
  - *Backup and restore*: 85 s, the same 13 collections, 841 documents and 26 indexes.
  - *Random histories*, whole jobs: Budget.Domain 48 min 33 s, Budget.Application 22 min 2 s, Accounts.Domain 9 min 31 s, Accounts.Application 3 min 39 s, Budget.Infrastructure 3 min 37 s. No property failed.
- **The gates:** `verify.ps1` with 5421 tests, 0 failed, 21 skipped; 705 of 705 hook checks.
- **Item 5:** *Tests on the newest MongoDB* passed in the run by hand on 1 Jan 2027 (144 s). The scheduled run of 4 Jan is still to come (step 33, item 7).
- **Not verified:** the scheduled start itself, and the issue that the last job opens when one of the new jobs fails (it skips on a branch). A failing property was tried locally, not on GitHub. No run of `mutate.mjs`, because no production code changed; the breaks listed above took its place. No end-to-end run: the step asks for none.
- *Merged as PR #160 (`2fd13d2`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
