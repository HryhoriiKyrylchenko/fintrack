# Step 3. A faster `verify.ps1` and hook self-test (M)

Status: done. Branch: `stage-2c/03-verify-speed`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E24](decisions.md#e24).

- **Agent:** `backend-implementer`
- **Depends on:** 2
- **Goal:** a check before a push does nothing twice.

## What we do (tests first)

1. `verify.ps1` runs the hook self-test only when a file other than `*.md` changed under `.claude/`, or `scripts/dev/*.mjs` or `verify.ps1` changed. The guidance check still always runs.
2. **First prove, then remove.** Plant a compile error inside `#if DEBUG`, run `sonar-check.ps1`, and see that `verify.ps1` fails and shows the error's line. If the line is not shown, print it. Only then leave out `Test-Build 'Debug'` where the Sonar check builds, and correct the description. A Debug-only warning must fail too. Today it would not: the Sonar build turns warnings-as-errors off, skips every result that is not a Sonar rule, and builds nothing when no C# or Razor file changed. So `sonar-check.ps1` exits with 2 and shows the line when any project's findings file holds an unsuppressed warning or error that is not a Sonar rule. It reads the findings files and not the build log, because an unchanged project is not compiled again. When Sonar has nothing to build but code changed (a `.csproj`, `Directory.Build.props`, a `.resx`), `verify.ps1` keeps its own Debug build.
3. Shorten the section `mutateLeftovers` in `test-mutate.mjs`: find what takes its time and share the copy or the build between its cases. Every case that it checks today stays.
4. `finish-step` (item 3) and `docs/CONVENTIONS.md` no longer ask for a separate Debug build.

## The self-test covers

- `verify.ps1` with only Markdown changed in `.claude/`: no self-test. With a hook, `settings.json` or a skill's script changed: self-test.
- A Sonar run that ends with exit code 2 makes `verify.ps1` fail and records no pass.
- Only a `.csproj` changed: the Debug build runs.

## Done when

- The planted Debug error and the planted Debug warning each fail the run, with their line in the output (quoted in the Result note, then removed).
- The self-test's number of checks is not lower than before, apart from cases that this step replaces by name.
- The Result note has the times of the self-test and of a full `verify.ps1` before and after, in the same power mode.

## Decided during the step

- The scripts that start the self-test are `scripts/dev/*.mjs`, `verify.ps1` and `sonar-check.ps1`, which the self-test now covers with a stub `dotnet`. `-Full` still runs it.
- `verify.ps1` keeps its Debug build exactly when no `.cs` or `.razor` file that still exists differs from the base. So it also runs when a C# file was only deleted, and with `-Full` when no code changed.
- `.github/workflows/scheduled.yml` does not start the self-test, although one section reads it: CI runs the self-test on every pull request.
- A warning of MSBuild or NuGet itself is not in the findings files. One that appears only in Debug is no longer caught when the Sonar check builds. No project file has a condition on Debug today.

## Result

- **Built:**
  - `verify.ps1`: the self-test starts only for what it covers; no Debug build of its own where the Sonar check builds; on exit code 2 it shows up to 20 lines of the Sonar check.
  - `sonar-check.ps1`: exit code 2 for any unsuppressed compiler or analyzer warning or error that is not a Sonar rule, in any project; the first 15 are listed as `file:line: code message`.
  - The self-test: new sections for the trigger, the Debug build, the exit code and `sonar-check.ps1` itself (`test-sonar.mjs`). `mutateLeftovers` is now three sections with a copy each, a fixed 4 s wait became a signal, and the longest sections start first.
  - `finish-step` (item 3) and CONVENTIONS.
- **The planted Debug-only faults,** each in a full run of the new `verify.ps1`, both in `AccountId.cs` and removed afterwards. Both runs failed and recorded no pass:
  - error: `src/Accounts/FinTrack.Accounts.Domain/Accounts/AccountId.cs:27: CS0029 Cannot implicitly convert type 'string' to 'int'`
  - warning: `src/Accounts/FinTrack.Accounts.Domain/Accounts/AccountId.cs:25: CS1030 #warning: 'planted Debug-only warning'`
  - Before the change, `sonar-check.ps1` passed the warning with exit code 0; only the Debug build of `verify.ps1` failed on it.
- **Times** in seconds, on mains, scheme Balanced (for the two "before" runs of `verify.ps1` the power line was noted only at the start):

  | | Before | After |
  |---|---|---|
  | Self-test alone, two runs | 98, 100 (611 checks) | 96, 87 (649 checks) |
  | `verify.ps1 -Full`, one `.cs` file changed, warm | 193 | 183, 183 |
  | of it the Debug build | 17 | none |

  - The gain is small: 10 s on a run with little to compile. The Release build and the tests were 12 to 16 s slower in the "after" runs, unexplained. In a run that compiled everything the Debug build took 63 s.
  - The larger gain is the self-test, about 90 s, that no longer runs when only Markdown changed under `.claude/`.
  - `mutateLeftovers` alone took 51 to 53 s; its three sections take 11, 5 and 23 s. The section `shortRuns` (66 s under load) now sets the length of the self-test. It was not reworked.
- **Found in review:** APPROVE with two MINOR findings, both fixed.
  - A C# file taken out of git but still on disk left no Debug build at all, because `verify.ps1` asked the disk and `sonar-check.ps1` asks git. Both ask git now, with a check that failed before the fix.
  - Two comments claimed that the trigger covers all that the self-test reads; they now name `scheduled.yml`.
- **Verified:** `verify.ps1 -Full` passed on the final scripts: 650 of 650 hook checks, both builds 0 warnings (Debug by `verify.ps1` itself, because no code differs), 5421 tests, 0 failed, 21 skipped. Before the review the implementer broke 22 rules one at a time in a copy outside the repository, 19 in the two PowerShell scripts and 3 in `mutate.mjs`; each was caught by at least one check. The reviewer confirmed that, the quoted lines and the "after" times in the implementer's transcript.
- **Not verified:** the breaks were not repeated after the two fixes. `sonar-check.ps1 -All` on the real solution. No hand mutations with `mutate.mjs` and no end-to-end run, because no app code changed. The scripts on Linux before CI.
- *Merged as PR #157 (`630c9fe`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
