---
paths:
  - "tests/**"
---

# Test conventions

Binding with `CLAUDE.md` for everything in `tests/`. What "done" means for a step, and the end-to-end run, are the skills `finish-step` and `e2e-run` (`.claude/skills/`).

- Names are prose (`AnOverlappingPause_IsRefused_AndAnAdjacentOneIsNot`), one behaviour each, assertions with Shouldly; invented amounts only (public reference data, such as a recorded Frankfurter answer, may be used as published: CLAUDE.md rule 14).
- Shared helpers: `tests/Common` (`FakeClock`, `ResultAssertions`, `AssemblyGraph`, linked into every test project by `tests/Directory.Build.props`); `FinTrack.Budget.Application.Tests/Fakes.cs` (`FakeLedger`, `CallLog`); `Histories/InMemoryBudget.cs` for the model test.
- MongoDB fixtures create a unique database per test class: `MongoDatabaseFixture` (Shared.Infrastructure), `BudgetFixture` (Budget.Infrastructure), `ApiFixture` (Api, built from `ApiComposition`).
- CsCheck properties run longer with the environment variable `CsCheck_Time=20` (seconds); run the model test that way once per step that changes Budget.
- A new or changed property test that also checks that it is not empty (that enough samples reached the interesting case) can fail by chance. Run it 20 times before you report it. If the check for emptiness fails in one run, fix the generator so that the case is common; do not weaken the check. If the property itself fails, that is a bug: keep the seed and find the cause.
- The guard tests must stay green: architecture and project references (`FinTrack.Shared.Tests/Architecture`), stable entry type names, contract enum copies, every validator registered, every error code with a text.
- The live Frankfurter test (`AgainstTheRealService`) and the two replay timing tests (`ReplaySpeedTests`, plan 1b step 19) are explicit, so they show as skipped. Stryker's runner runs explicit tests, so the Budget.Infrastructure run filters the timing tests out (skill `mutation-testing`).
- Integration tests need MongoDB: `FINTRACK_TEST_MONGO`, default `mongodb://localhost:27017/?replicaSet=rs0`.

## Pitfalls

- `dotnet test` needs `--project` for one project (MTP mode).
- After Stryker run `dotnet build --no-incremental`.
- A validator not registered in `AddBudget` silently does not run (step 1b-10).
- A `string` component parameter needs `@` before an expression.
- Renaming a C# property never changes storage or JSON names, but a missing mapping case throws at run time, so the Api tests are the safety net.
