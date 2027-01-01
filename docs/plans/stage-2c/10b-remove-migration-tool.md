# Step 10b. Remove the C23 migration tool (R)

Status: todo. Branch: `stage-2c/10b-remove-migration-tool`. Plan: [stage 2c](../stage-2c-plan.md).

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
