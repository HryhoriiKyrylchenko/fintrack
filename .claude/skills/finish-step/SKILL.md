---
name: finish-step
description: The FinTrack "done means" checklist for a plan step or a code task, run before reporting it done or asking for review (build, tests, hand mutations, end-to-end and UI checks, line endings, the Result note and the docs sync). Use when an implementation is believed complete.
---

# Finish a step

Do each item, or say why it does not apply. Report what was verified and what was not; never claim an unrun check.

## Who does what

In a plan step each check has one owner, so that nobody repeats it. A single task without an orchestrator does all of them.

| Item | Owner |
|---|---|
| 1 Tests first; 3 builds; 4 touched projects and the longer model test; 6 for its own files | the implementer |
| 2 Hand mutations; 5 End to end | `tester` |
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
2. **Hand mutations:** break the new code 3 to 5 times, one change at a time, and see that a test fails each time.
   - Leave them out in a step that ran Stryker and applied its survivors by hand: they would repeat that work. Say so in the Result note. New production code that Stryker did not see still gets them.
   - Write the list as a JSON file in the scratchpad and run `node scripts/dev/mutate.mjs <list.json>` in the background. The format is at the top of the script: a name, the file, `old` (matches exactly once), `new`, and the test projects that should catch it, each with a filter if that helps.
   - It works on a copy of the working tree in the temp folder. The repository, its builds and the gates stay as they are, so nothing is restored or rebuilt afterwards. Never mutate a file in the repository by hand.
   - It runs the tests without a mutation first, then applies each mutation alone. Exit code 0 means that all were caught, 1 that one or more were not, 2 that it did not run.
   - Take the report from `<list>.result.json`: each mutation, its outcome and how many tests caught it. "Survived" is a missing test or an equivalent mutant: say which and why. "Not compiled", "timed out" and "no result" say nothing about the tests: change the mutation and run it again.
   - The first run takes about 5 minutes, because it builds the copy; later a mutation takes 10 to 35 seconds. It does not see explicit tests.
3. **Build:** `dotnet build -c Release` with 0 warnings. Warnings are errors. Debug needs no build of its own: the Sonar check builds it and fails on its warnings. Only when no `.cs` or `.razor` file differs from `main` (a `.csproj`, `Directory.Build.props` or `.resx` alone, or a deleted file) does Sonar build nothing; then run `dotnet build -c Debug` too, as `verify.ps1` does. The usual cause is IDE1006: private fields are camelCase with no `_`.
   - **Sonar:** then run `pwsh scripts/dev/sonar-check.ps1` (about 35 to 75 seconds; a first run about 3 minutes). It lists the Sonar findings in the files that differ from `main`; never run it during another build.
     - Fix a finding when the fix makes the code clearer or safer. Never change behaviour, a contract or a documented exception only to satisfy a rule.
     - Report the findings you leave, with the reason. A finding in code the change did not touch may stay.
     - Exit code 2 means that the check did not run, or that the Debug build has an error or a warning that is not a Sonar rule, in any file. Its lines are in the output: fix it. Sonar findings are not listed in that case: say so, never "no findings".
4. **Tests:**
   - Run the touched projects: `dotnet test --project <path>`.
   - Then run everything as CI does: `dotnet test --solution FinTrack.sln -c Release --no-build`. Always run the whole suite: a contract change can break pinned tests in another project.
   - In a step that changes Budget, run the model test once with `CsCheck_Time=20`.
   - Give the counts before and after, taken from the runner's "total:" line.
5. **End to end** if the step asks for it: the skill `e2e-run`. UI changes are checked at 360 and 1280 px, in light and dark.
   - When the step changes a page that the end-to-end suite covers, you may also run the suite (`pwsh scripts/run-e2e.ps1`, with `-Filter <class>` for a part of it). It is not required: it runs weekly in CI and at the end of a stage. If a step changes a text, a role or a flow that the suite uses, change the suite in the same step.
6. **Hygiene:**
   - Edited files have LF endings (`git ls-files --eol`). The `edit-check` hook flags CR, a BOM and invisible characters after each Edit or Write; files written by scripts or shell commands still need this check.
   - `git diff --check main` is clean.
   - No new characters above U+007F unless deliberate (compare with `git show main:<file>`).
     - `docs/plans/stage-*-plan.md` and `docs/plans/stage-*/` are ASCII only: write "~", "-" and "to".
     - ARCHITECTURE, DESIGN, DECISIONS, test-audit, CLAUDE.md and the .resx hold deliberate ones.
   - New untracked files have no trailing blanks (`awk '/[ \t]$/'`), and no CR (`tr -cd '\r' < file | wc -c`).
   - `node scripts/dev/guidance-check.mjs` is clean: the frontmatter of agents, skills and rules, the agents of pending plan steps, the paths and type names in backticks in agents and rules, and the links of every `*.md`.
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
   - The last step of a stage also brings `.claude/agents/*.md` and `.claude/rules/entry-types.md` up to date with what the stage built. `guidance-check.mjs` finds a name that is gone, not a context, command or page that is missing.
9. **Commit and push:** in a step started with `/run-plan-step`, the orchestrator does both once the gates pass, and the developer reviews the pull request. Any other change waits for the developer's review before the commit.
