# Step 10b. Remove the C23 migration tool (R)

Status: done. Branch: `stage-2c/10b-remove-migration-tool`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E3](decisions.md#e3).

- **Agent:** `backend-implementer`
- **Depends on:** 10
- **Goal:** the one-time tool is gone before the shapes that it knows change. Nothing in the app changes.

It comes here and not later: its projects and tests know Budget's stored shapes, so each step of the redesign would have to keep them alive.

## What we do

1. Delete `src/Tools/FinTrack.Tools.Migrate`, `tests/FinTrack.Tools.IntegrationTests`, `MigrationPremiseTests` and `MigrationWindowFunctionTests`, with their lines in `FinTrack.sln`, CI and `docs/CONVENTIONS.md`.
2. `scripts/dev/api-fingerprint.ps1` goes too, if nothing else uses it.
3. `backup-local.ps1` keeps `ledgerHeads` in its marker; comments that name the tool name `test-backup.ps1` (step 6).
4. The guard role `Tool` and its tests in the architecture rules stay (E3).
5. Docs: ARCHITECTURE 2.2, 2.3, 7 and 14 (history, "none is pending"), CLAUDE.md rules 5 and 9, `.claude/rules/backend.md`, GETTING-STARTED ("Move a stage 2a database" goes), a row in DECISIONS.

## Done when

- `git grep -nE "Tools\.Migrate|accounts-from-budget|api-fingerprint" -- src tests scripts .github .claude` finds only the cases in `.claude/hooks/test-hooks.mjs` and in `tests/FinTrack.Shared.Tests/Architecture/ArchitectureRulesTests.cs`. Both test rules that stay (the guard on the database `fintrack`, the role `Tool`), and neither needs the project to exist.
- The test total falls by exactly the deleted tests (both totals in the Result note).
- `scripts/dev/test-backup.ps1` still passes.

## Decided during the step

- `MigrationWindowTests` (Budget.Infrastructure, 2 tests) is not in the step's list. It stays as `UnknownEntryTypeTests`, with the same assertions: it pins that Budget refuses an entry type it does not know and then writes nothing.
- `ledgerHeads` stays in the backup marker, as item 3 says, but no script reads it back: `test-backup.ps1` compares the databases themselves. E3 ("step 6 uses them") is wrong there; the comment in `backup-local.ps1` says what is true.
- Outside the tool's own tests, only `MigrationPremiseTests` pinned the stored values `Archived` and `Cash` and an observation's `externalId`. They are still live formats, so existing tests of the Accounts storage assert them now; no test was added.
- The exemption of S6966 for `src/Tools/` in `sonar-check.ps1` is gone, because nothing is left that it covers.
- GETTING-STARTED and README name what a stage 2a database does now, and a commit that still has the tool (`de80495`).

## Result

Done 2 Jan 2027. The one-time migration of plan 2 C23 and its tool are gone; the app behaves as before.

- **Built:**
  - Deleted: `src/Tools`, `tests/FinTrack.Tools.IntegrationTests`, `MigrationPremiseTests`, `MigrationWindowFunctionTests` and `scripts/dev/api-fingerprint.ps1`, with their entries in `FinTrack.sln`. CI named none of them. In the code that stays, only comments changed.
  - Docs: ARCHITECTURE 2.2, 2.3, 4, 7 and 14, CLAUDE.md rules 5 and 9, `.claude/rules/backend.md`, CONVENTIONS, GETTING-STARTED, README and a row in DECISIONS. The rule for a recorded one-time migration, its owner exception and the guard role `Tool` stay; none is pending.
- **Settled during the step:** see "Decided during the step".
- **Found in review:** round 1, CHANGES REQUIRED, three findings in the docs, all fixed: one sentence in ARCHITECTURE 2.2 still spoke of the migration as present (MAJOR), `de80495` was called the last commit with the tool, and the history did not say that the migration was run once. Round 2: APPROVE, no findings.
- **Verified:**
  - `verify.ps1`: total 5528, failed 0, skipped 46 (explicit), 0 warnings. `main` had 5591: 63 fewer, which are the deleted 55 (`FinTrack.Tools.IntegrationTests`), 6 (`MigrationPremiseTests`) and 2 (`MigrationWindowFunctionTests`). After the fixes in the docs it passed again, without builds and tests, because no code had changed.
  - Sonar: one finding, S3011 in `AccountsMongoMapping.cs`, in old code. It stays: the mapping has to find the private constructor by reflection. It shows because a comment in that file changed.
  - The search of "Done when" finds only `test-hooks.mjs` and `ArchitectureRulesTests.cs`.
  - `test-backup.ps1`: exit 0, "Equal: 13 collections, 835 documents, 26 indexes compared."
  - Four hand mutations, all caught: the element name `externalId` and the stored values `Archived` and `Cash` (each by the extended test), and a read that skips the unknown type (by both tests of `UnknownEntryTypeTests`).
- **Not verified:**
  - No end-to-end run for this step, which asks for none; the browser suite runs on the pull request.
  - No test covers any more that Budget refuses a stored `BalanceObserved` in the Api, where the Accounts mapping is registered too; `UnknownEntryTypeTests` covers it with Budget's own fixture.
  - That nothing else served only the deleted code rests on a text search, not on a compiler analysis.
