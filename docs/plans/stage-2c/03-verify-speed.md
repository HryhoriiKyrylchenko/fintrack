# Step 3. A faster `verify.ps1` and hook self-test (M)

Status: todo. Branch: `stage-2c/03-verify-speed`. Plan: [stage 2c](../stage-2c-plan.md).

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
