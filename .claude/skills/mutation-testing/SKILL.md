---
name: mutation-testing
description: Run Stryker.NET mutation testing on FinTrack's kernel, Domain, Application and Infrastructure projects, classify the survivors, clean up the test databases, and time journal replay (ReplaySpeedTests). Use for a test audit, a phase's mutation-testing step, or when asked how well the tests catch bugs or how fast replay is.
---

# Mutation testing and replay timing

Stryker changes the code in small ways (`>` to `>=`, a removed line, `All` to `Any`) and reports every change no test notices. The per-step hand mutations are a different check: skill `finish-step`, item 2. Earlier rounds, their scores, survivors and limits: `docs/testing/test-audit.md`; a new round adds a section there.

**Ask the developer before running Stryker.** A run takes minutes to an hour, and it leaves mutated builds in `bin/` that need a clean rebuild afterwards.

## Run Stryker

From the repository root, once: `dotnet tool restore` (Stryker.NET is a local tool, `dotnet-tools.json`). The checkout must have been built once (`dotnet build`), or Stryker's project analysis fails.

Run each project from its test project's folder, with the shared configuration (`stryker-config.json`: MTP runner, `target-framework`, ignored argument guards):

```
cd tests/FinTrack.Budget.Domain.Tests
dotnet stryker --config-file ../../stryker-config.json --project FinTrack.Budget.Domain.csproj
```

The same from `tests/FinTrack.Budget.Application.Tests` with `--project FinTrack.Budget.Application.csproj`, and from `tests/FinTrack.Shared.Tests` with `--project FinTrack.Shared.Kernel.csproj`. The Infrastructure projects need MongoDB running:

```
cd tests/FinTrack.Shared.Infrastructure.IntegrationTests
dotnet stryker --config-file ../../stryker-config.json --project FinTrack.Shared.Infrastructure.csproj --test-project FinTrack.Shared.Infrastructure.IntegrationTests.csproj --test-project ../FinTrack.Shared.Tests/FinTrack.Shared.Tests.csproj
cd ../FinTrack.Budget.Infrastructure.IntegrationTests
dotnet stryker --config-file ../../stryker-config.json --project FinTrack.Budget.Infrastructure.csproj --test-case-filter "FullyQualifiedName!~ReplaySpeedTests"
```

Accounts: from `tests/FinTrack.Accounts.Domain.Tests` with `--project FinTrack.Accounts.Domain.csproj`, from `tests/FinTrack.Accounts.Application.Tests` with `--project FinTrack.Accounts.Application.csproj`, and from `tests/FinTrack.Accounts.Infrastructure.IntegrationTests` with `--project FinTrack.Accounts.Infrastructure.csproj` (needs MongoDB; no filter or extra `--test-project`).

- The weekly job (`.github/workflows/scheduled.yml`, `mutation`) runs the same list. A new context's projects follow the same pattern; add them to that matrix in the same change.
- The `--test-case-filter` matters: Stryker's MTP runner runs explicit tests while it captures coverage, and the timing tests make the run time out with every mutant left "Pending".
- Not the Web project (Stryker cannot compile Blazor WebAssembly) and not the Api (thin by design); both are covered by hand mutations.
- The HTML report is in `StrykerOutput/<time>/reports/` (ignored by git); `mutation-report.json` beside it lists every mutant with its status.
- Before a round, drop the leftover test databases (below) and check free memory: the Infrastructure runs need about 4 GB free. The eight projects took about 65 minutes in the phase 2 round.

**Afterwards, always**, from the repository root:

```
dotnet build --no-incremental
dotnet build -c Release --no-incremental
```

## Read the result

- Read the survivors and the doubtful kills, not the score. The score varies between runs: a slow machine turns tests into time-outs, which count as kills (one run counted 294 time-outs and took three times as long). MTP support is a preview, so which tests run for a mutant is not fully reliable.
- An agent (`test-writer`) makes the first classification, one project group per call: it reads the survivor list and the classes that earlier rounds accepted. The orchestrator gets the counts per project and class and the doubts, not the lists: they stay in its context for the rest of the step.
- Classify each survivor: **missing test** (write it, tests first, invented amounts) or **equivalent** (say why: equal boundaries, an unreachable arm, a cached value that equals the computed one). Check doubtful ones with `node scripts/dev/mutate.mjs <list.json>` (skill `finish-step`, item 2). It takes a list of any length and applies each mutant alone, so a batch by hand is not needed; the audit counts from its result file.
- Report for each survivor how it was checked: **applied alone**, **applied in a batch** (name the batch; which test catches which mutant is then partly reasoned) or **by reading**. The audit, the Result note and the pull request take their wording from these counts: "every" and "each" only if no survivor is left in the other groups.
- `mutate.mjs` builds without the code-style rules, as Stryker does, so a mutant that Stryker could compile also compiles there. It works on a copy, never on mutated files in `src/`; Stryker itself still leaves mutated builds in `bin/`.
- Record the round in `docs/testing/test-audit.md`: scores before and after, survivors by class, gaps closed with their new tests, new limits.

## Clean up the test databases

A mutant that times out, or a stopped run, leaves test databases behind: `fintrack_it_<date>_<time>_<id>` and `fintrack_budget_<date>_<time>_<id>`. Drop those and nothing else. **Never `fintrack`**, which holds the developer's real data:

```
mongosh "mongodb://localhost:27017/?replicaSet=rs0" --quiet --eval 'db.adminCommand({listDatabases:1,nameOnly:true}).databases.map(d => d.name).filter(n => /^fintrack_it_\d{8}_\d{6}_[0-9a-f]{16}$/.test(n) || /^fintrack_budget_\d{8}_\d{6}_[0-9a-f]{12}$/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'
```

## Replay timing (rule 6)

Explicit tests on a generated journal: a few minutes for the realistic size, about five for the large one. Release build, MongoDB running, nothing else heavy on the machine (a parallel build or agent shifts the figures by tens of milliseconds):

```
dotnet build -c Release
dotnet test --project tests/FinTrack.Budget.Infrastructure.IntegrationTests -c Release --no-build --filter-class "*ReplaySpeedTests*" --explicit only --output Detailed
```

Add `--filter-method "*RealisticSize*"` or `"*LargeSize*"` for one size; set `FINTRACK_REPLAY_SPEED_OUT` to a file path to have the tables appended there. Compare with "Replay speed" in `docs/testing/test-audit.md` and record the new run there. Propose (not build) a stored projection only if a warm median at the realistic size exceeds 200 ms (ARCHITECTURE rule 6, plan 2 C9).
