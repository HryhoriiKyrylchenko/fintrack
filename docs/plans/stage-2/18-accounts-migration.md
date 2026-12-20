# Step 18. Migration of accounts and balances out of Budget (C)

Phase 2, Accounts context (before stage 2b). Status: todo. Branch: `stage-2/18-accounts-migration`.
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
