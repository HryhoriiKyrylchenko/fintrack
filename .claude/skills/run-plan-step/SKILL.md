---
name: run-plan-step
description: Orchestrate one FinTrack stage-plan step end to end with subagents — read the step file, brief the assigned agent with only what it needs, review, fix rounds, Result note, branch and pull request. Use when the developer asks to do, continue or finish a plan step ("do step N", "next step").
---

# Run one plan step

The plan index is `docs/plans/stage-<phase>-plan.md`, with "Rules for every step" and the Steps table. Each step is one file, `docs/plans/stage-<phase>/NN-short-name.md`. Decisions are in `docs/plans/stage-<phase>/decisions.md`, and the scenario rows are in `scenario.md` next to them.

## 1. Prepare

- Read the plan index ("Rules for every step" and the table) and the step file. Read only the decisions the step file names.
- Check that every step in "Depends on" is `done`.
- Branch `stage-<phase>/NN-short-name` from an up-to-date `main`. The branch name is in the step file.
- Show the developer the step's plan in a few lines, with a recommendation wherever there is a trade-off, then go on. Wait only when a decision changes stored data, a contract's meaning or a visible design rule, or adds a package. Record what was decided in the step file under "Decided with the developer before the step".

## 2. Delegate

Use the agent from the step's **Agent** field:

| Work | Agent | Model |
|---|---|---|
| Budget write path, replayed state, rules, invariants | `budget-ledger` | sonnet; pass `model: "opus"` for a C step |
| Read-only queries and DTOs, a refactor inside one project | `implementer` | sonnet |
| Kernel, `Shared.Infrastructure`, work across contexts, upcasters, auth | `senior-implementer` | opus |
| Web | `frontend-implementer` | sonnet |
| Mechanical copies | `scaffolder` | haiku |
| Tests after the fact, mutation testing | `test-writer` | sonnet |
| Bugs, failing builds or tests | `debugger` | sonnet; it stops when the fix touches an invariant or the write path, and the fix goes to `budget-ledger` |
| Docs-only (R) steps | you, the orchestrator | — |

Brief the agent with only what it needs. Subagents start cold, and `CLAUDE.md` and the path rules load by themselves.

- The step file path, and the decision files or anchors it names (`decisions.md#c13`).
- The scenario rows it must run, if any (`scenario.md`).
- The results of earlier steps it relies on: a few lines, not whole Result notes.
- "Follow the skill `finish-step`; for the end-to-end run, the skill `e2e-run`."
- "Do not read the whole plan, `docs/DECISIONS.md` or the previous stage plans unless the step file sends you there."

## 3. Review

- After the agent reports, run `code-reviewer` with the step file path and the branch.
- **CHANGES REQUIRED:** send only the CRITICAL and MAJOR findings back to the same agent with `SendMessage`, saying "the step file and the rules are unchanged; fix only these". Then review again.
- Escalate a `budget-ledger` run on sonnet to `model: "opus"` (instead of handing it to `senior-implementer`) when the review reports a CRITICAL finding, or the same MAJOR finding twice.
- After 2 fix rounds, stop and ask the developer.
- Fix MINOR findings and NITs too, or list them in the Result note.
- Stop each agent with `TaskStop` once its work is done.

## 4. Close

- Write the Result note in the step file (see `finish-step`).
- Show the developer the summary: what was built, the review findings that are still open, and what was not verified.
- **No commit or push before the developer's review.** After approval:
  1. One conventional commit, with the attribution trailer.
  2. Push and open the pull request with `gh` (use its full path if it is not on PATH).
  3. Wait for green CI.
  4. The developer merges.
  5. Delete the branch on GitHub and locally, and pull `main`.
  6. Set the step's status to `done` in the index table.
- Stop after each step. Do not start the next one without the developer's word.
