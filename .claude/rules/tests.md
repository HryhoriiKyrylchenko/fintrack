---
paths:
  - "tests/**"
---

# Test conventions

Binding with `CLAUDE.md` for everything in `tests/`. What "done" means for a step, and the end-to-end run, are the skills `finish-step` and `e2e-run` (`.claude/skills/`).

- Names are prose (`AnOverlappingPause_IsRefused_AndAnAdjacentOneIsNot`), one behaviour each, assertions with Shouldly; invented amounts only (public reference data, such as a recorded Frankfurter answer, may be used as published: CLAUDE.md rule 14).
- Shared helpers: `tests/Common` (`FakeClock`, `ResultAssertions`, `AssemblyGraph`, linked into every test project except `FinTrack.E2E.Tests` by `tests/Directory.Build.props`); `FinTrack.Budget.Application.Tests/Fakes.cs` (`FakeLedger`, `CallLog`); `Histories/InMemoryBudget.cs` for the model test.
- MongoDB fixtures create a unique database per test class: `MongoDatabaseFixture` (Shared.Infrastructure), `BudgetFixture` (Budget.Infrastructure), `ApiFixture` (Api, built from `ApiComposition`).
- CsCheck properties run longer with the environment variable `CsCheck_Time=20` (seconds); run the model test that way once per step that changes Budget. The weekly job *Random histories* runs those of `FinTrack.Budget.Domain.Tests`, `FinTrack.Budget.Application.Tests`, `FinTrack.Budget.Infrastructure.IntegrationTests`, `FinTrack.Accounts.Domain.Tests` and `FinTrack.Accounts.Application.Tests` for 180 seconds each; a new Budget or Accounts test project with a property joins its matrix (`.github/workflows/scheduled.yml`).
- The weekly restore test (`scripts/dev/test-backup.ps1`) lists every collection of the app and fails on one it does not know: add a new collection there in the same change. It fills its database through `ApiFixture` (`FINTRACK_BACKUP_SEED_DATABASE`, for this script only).
- A new or changed property test that also checks that it is not empty (that enough samples reached the interesting case) can fail by chance. Run it 20 times before you report it. If the check for emptiness fails in one run, fix the generator so that the case is common; do not weaken the check. If the property itself fails, that is a bug: keep the seed and find the cause.
- The guard tests must stay green: architecture and project references (`FinTrack.Shared.Tests/Architecture`), stable entry type names, contract enum copies, every validator registered, every error code with a text.
- The live Frankfurter test (`AgainstTheRealService`) and the two replay timing tests (`ReplaySpeedTests`, plan 1b step 19) are explicit, so they show as skipped. Stryker's runner runs explicit tests, so the Budget.Infrastructure run filters the timing tests out (skill `mutation-testing`).
- The end-to-end suite (`FinTrack.E2E.Tests`, plan 2 C29) runs with `pwsh scripts/run-e2e.ps1`, in CI on every pull request, and never as part of `dotnet test`:
  - A test that drives the app derives from `E2ETest` and is `[Fact(Explicit = true)]` (a guard test requires it). Each class gets its own app and database. The harness's own logic has normal fast tests.
  - Safety, because the bash guard does not see what a test does: the database name is generated (`fintrack_e2e_suite_*`), and no setting, parameter or variable may choose one; the server must be this machine; a published Api with a `local.settings*.json` is refused; before the first write the Api must prove that it is on that database; the drop comes only after the Api has stopped. Do not weaken one of these, and never use an app that already runs.
  - `<database>.session.json` in `TestResults/e2e` names the database and the process IDs. It is deleted only after a complete cleanup, so one that is left names what a killed run left behind.
  - `Phase2Scenario` runs the rows of `docs/plans/stage-2/scenario.md` in order, in one test: a change to a row changes its `Row<N>Async` too. Page helpers (`Pages/`) find elements by role, label and text; an element that cannot be found so gets a role or a name in the app, never a test ID.
  - `Behaviour/` holds what only a browser shows (a held or lost answer, focus, a covered label, a reload). All of its tests share one app, one database and one owner: each creates its own buckets, asserts on those only, and leaves nothing changed for the others (the settings are saved again before each test; a test that changes the rate source puts it back). They do not assert converted figures of past days, because removing the stored rates leaves the record of the days covered. Data may be prepared through the Api there, in `Phase2Scenario` never. A test that repeats a calculation of the domain tests is left out.
  - `tests/FinTrack.E2E.Tests/Explore/` is ignored by git: the charters of an exploratory session (skill `e2e-run`), deleted at its end.
  - The Api's host ID is set with `AzureFunctionsWebHost__hostid`, not with `AzureFunctionsJobHost__id`; Azurite's lock names show which ID is in use.
- Integration tests need MongoDB: `FINTRACK_TEST_MONGO`, default `mongodb://localhost:27017/?replicaSet=rs0`.

## Pitfalls

- `dotnet test` needs `--project` for one project (MTP mode).
- After Stryker run `dotnet build --no-incremental`.
- A validator not registered in `AddBudget` silently does not run (step 1b-10).
- A `string` component parameter needs `@` before an expression.
- Renaming a C# property never changes storage or JSON names, but a missing mapping case throws at run time, so the Api tests are the safety net.
