---
name: finish-step
description: The FinTrack "done means" checklist for a plan step or a code task, run before reporting it done or asking for review: build, tests, hand mutations, end-to-end and UI checks, line endings, the Result note and the docs sync. Use when an implementation is believed complete.
---

# Finish a step

Do each item, or say why it does not apply. Report what was verified and what was not; never claim an unrun check.

## Who does what

In a plan step each check has one owner, so that nobody repeats it. A single task without an orchestrator does all of them.

| Item | Owner |
|---|---|
| 1 Tests first; 3 builds; 4 touched projects and the longer model test; 6 for its own files | the implementer |
| 2 Hand mutations; 5 End to end | `test-writer` |
| 3 Sonar, 4 the whole suite and 6 for the whole diff, all with `scripts/dev/verify.ps1`; 7 Result note; 8 Docs sync | the orchestrator |
| None: it uses the results in its brief | `code-reviewer` |

**The gates.** `pwsh scripts/dev/verify.ps1` runs items 3, 4 (the whole suite) and 6 in one go and prints a short verdict, with the logs' path. Run it in the background, after the docs sync, while no other build runs. Its result and the verdict of `code-reviewer` are stored for exactly the content they saw, and a hook blocks `git push` and `gh pr create` without both.
- When only documents changed since a full pass on the same code (`docs/`, `*.md` in the root and in `.claude/`), `verify.ps1` leaves out the builds, the tests and Sonar by itself and says so; `-Full` runs them.
- Any later change makes both stale, a comment or a doc too. Only `docs/plans/` is exempt, so the Result note comes last; the push still scans every commit for secrets and personal data. A new commit does not take such a value out of the history: stop and tell the developer.
- `node .claude/hooks/gate.mjs status` shows where the gates stand. Commit and push in two commands.
- Sonar findings do not fail the run: fix them, or name the reason for each that stays.
- If a gate is wrong, say so and stop; never work around it.

## The checklist

1. **Tests first** were written for every new rule and every failure branch. Properties (CsCheck) cover each new invariant or calculation. A new Budget command is in `BudgetModelTests` (generator, `Kind`, its case, the accepted-and-rejected coverage check) and `StateKeepsChangingTests`.
2. **Hand mutations:** break the new code 3 to 5 times, one change at a time, each compiling. Confirm that a test fails each time, then restore the code. Report each mutation and how many tests caught it, and report equivalent mutants honestly. Stryker runs on whole projects only, in its own step.
   - Leave them out in a step that ran Stryker and applied its survivors by hand: they would repeat that work. Say so in the Result note. New production code that Stryker did not see still gets them.
   - Use a harness script (a `.ps1` in the scratchpad), run from the repository root:
     - one exact replacement per mutation, checked to match exactly once;
     - one test project and filter per mutation, chosen to catch it;
     - each file restored by writing its content back and setting `LastWriteTime` to now, with a hash check against the original.
   - A mutation must keep the code compiling. A constant `false &&` gives an unreachable-code warning, and dropping the last use of a namespace gives IDE0005; both are errors here.
   - A non-zero exit is not "caught" until the log shows a test total and failed tests.
   - Never run the harness while a reviewer is reading the files it edits.
   - Afterwards run `dotnet build --no-incremental`.
3. **Build:** `dotnet build -c Debug` and `dotnet build -c Release`, both with 0 warnings. Warnings are errors. The usual cause is IDE1006: private fields are camelCase with no `_`.
   - **Sonar:** then run `pwsh scripts/dev/sonar-check.ps1` (about 35 to 75 seconds; a first run about 3 minutes). It lists the Sonar findings in the files that differ from `main`; never run it during another build.
     - Fix a finding when the fix makes the code clearer or safer. Never change behaviour, a contract or a documented exception only to satisfy a rule.
     - Report the findings you leave, with the reason. A finding in code the change did not touch may stay.
     - Exit code 2 means the check did not run: say so, never "no findings".
4. **Tests:**
   - Run the touched projects: `dotnet test --project <path>`.
   - Then run everything as CI does: `dotnet test --solution FinTrack.sln -c Release --no-build`. Always run the whole suite: a contract change can break pinned tests in another project.
   - In a step that changes Budget, run the model test once with `CsCheck_Time=20`.
   - Give the counts before and after, taken from the runner's "total:" line.
5. **End to end** if the step asks for it: the skill `e2e-run`. UI changes are checked at 360 and 1280 px, in light and dark.
6. **Hygiene:**
   - Edited files have LF endings (`git ls-files --eol`). The `edit-check` hook flags CR, a BOM and invisible characters after each Edit or Write; files written by scripts or shell commands still need this check.
   - `git diff --check main` is clean.
   - No new characters above U+007F unless deliberate (compare with `git show main:<file>`).
     - `docs/plans/stage-*-plan.md` and `docs/plans/stage-*/` are ASCII only: write "~", "-" and "to".
     - ARCHITECTURE, DESIGN, DECISIONS, test-audit, CLAUDE.md and the .resx hold deliberate ones.
   - New untracked files have no trailing blanks (`awk '/[ \t]$/'`), and no CR (`tr -cd '\r' < file | wc -c`).
   - No financial data, secrets or `local.settings.json` in the change. Invented amounts only for anything about an owner.
7. **Result note:** in the step file `docs/plans/stage-<phase>/NN-*.md`, add a "Result" with these parts:
   - **Built**
   - **Settled during the step**
   - **Found in review**
   - **Verified** (with counts)
   - **Not verified**
   - Check every count in the note against the logs.
   - Keep figures and wording consistent across every doc that cites them; grep before reporting.
   - Set the step's status in the Steps table of `docs/plans/stage-<phase>-plan.md` to `done` in the step's own commit, which is merged with it (skill `run-plan-step`).
8. **Docs sync** when a decision changed:
   - `docs/ARCHITECTURE.md`, with a row in `docs/DECISIONS.md`
   - `CLAUDE.md`
   - `.claude/rules/*.md`
   - `docs/CONVENTIONS.md`
   - `docs/DESIGN.md`
9. **Commit and push:** in a step started with `/run-plan-step`, the orchestrator does both once the gates pass, and the developer reviews the pull request. Any other change waits for the developer's review before the commit.
