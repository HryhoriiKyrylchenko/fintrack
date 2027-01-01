# Step 6. Weekly: restore a backup, longer random histories (M)

Status: todo. Branch: `stage-2c/06-ci-weekly`. Plan: [stage 2c](../stage-2c-plan.md).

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
