---
name: run-plan-step
description: Orchestrate one FinTrack stage-plan step end to end with subagents — read the step file, brief the assigned agent with only what it needs, review, fix rounds, Result note, branch and pull request. Use when the developer asks to do, continue or finish a plan step ("do step N", "next step").
---

# Run one plan step

The plan index is `docs/plans/stage-<phase>-plan.md`, with "Rules for every step" and the Steps table. Each step is one file, `docs/plans/stage-<phase>/NN-short-name.md`. Decisions are in `docs/plans/stage-<phase>/decisions.md`, and the scenario rows are in `scenario.md` next to them.

## Keep the orchestrator's context small

You run on the most expensive model, and every turn re-reads your whole context, so your context is the main cost of a step (`.claude/skills/token-usage/results.md`: about 70 % in step 13). Subagents do the reading and the long-running work; you decide and check.
- **Read narrowly.** Read the step file, the decisions it names, and the parts of the code a decision depends on. Find those parts with grep (`-n`, a few lines of context) or Read with offset and limit. Do not read whole source files "for background": the implementer reads code. Do not read other steps' notes unless the step file points to them.
- **Never read the same thing twice.** Note what you need from a file the first time you read it. Read a diff once, as `git diff --stat` first and then per file, only for the files you need to check.
- **Keep output short.** Cut long command output with `head`, `tail` or `cut -c1-200`. Builds and test runs report their last lines only; read the full log only when something fails. Grep a long-lined file (DECISIONS, the plans) with `cut` so a match does not return a whole table row.
- **Look at images sparingly.** Each screenshot stays in your context for the rest of the session.

## 1. Prepare

- Read the plan index ("Rules for every step" and the table) and the step file. Read only the decisions the step file names.
- Check that every step in "Depends on" is `done`.
- Branch `stage-<phase>/NN-short-name` from an up-to-date `main`. The branch name is in the step file.
- **Record the previous step's token usage**, as the first commit on the branch:
  - Run `node .claude/skills/token-usage/scripts/token-usage.mjs --branch <previous step's branch>`. It prints a ready block for each ended session of that step, and lists the sessions it skipped (those that only mention the branch).
  - Add the blocks to `.claude/skills/token-usage/results.md` under "Later steps", in the format of the blocks there. Fill in the step and its kind, shorten the agent names, merge a step's two sessions (handover) into one block if there are two, and write one line on what changed or was learned, compared with a step of similar kind.
  - Commit only that file: `docs: record step N's token usage`, with the attribution trailer. The developer allowed this one commit without review; it stays local and is pushed with the step's pull request. Every other commit still waits for review (section 4).
  - If the script finds no session (the SessionEnd hook is not registered on this machine, or the previous step ran in this same session, which has not ended yet), skip this and say so.
- Show the developer the step's plan in a few lines, with a recommendation wherever there is a trade-off, then go on. Wait only when a decision changes stored data, a contract's meaning or a visible design rule, or adds a package. Record what was decided in the step file under "Decided with the developer before the step".

## 2. Delegate

Use the agent from the step's **Agent** field:

| Work | Agent | Model |
|---|---|---|
| Ledger write path (Budget, Accounts, later every journal), replayed state, rules, invariants, moves between ledgers and their migrations | `ledger` | sonnet; pass `model: "opus"` for a C step |
| Every other back-end change: queries, reports, DTOs, FX, kernel, `Shared.Infrastructure`, work across contexts, upcasters, auth, scripts, mechanical copies | `backend-implementer` | sonnet; pass `model: "opus"` for the kernel, `Shared.Infrastructure`, auth or an upcaster |
| Web | `frontend-implementer` | sonnet |
| Tests after the fact, mutation testing, the verification run (e2e and hand mutations, section 3) | `test-writer` | sonnet |
| Bugs, failing builds or tests | the area's implementer, with the skill `fix-bug` | as above; a fix that touches an invariant or the write path goes to `ledger` |
| A step file that no longer fits the code, or that failed its review twice | `planner` (mode drift or rescope) | opus |
| Docs-only (R) steps | you, the orchestrator | — |

Brief the agent with only what it needs. Subagents start cold, and `CLAUDE.md`, `.claude/rules/shell.md` and the path rules load by themselves, so do not repeat them.

- The step file path, and the decision files or anchors it names (`decisions.md#c13`).
- The scenario rows it must run, if any (`scenario.md`).
- The results of earlier steps it relies on: a few lines, not whole Result notes.
- "Do the implementer's items of the skill `finish-step`."
- "Do not read the whole plan, `docs/DECISIONS.md` or the previous stage plans unless the step file sends you there."
- "Do not run the end-to-end run, the hand mutations or the full suite: the orchestrator does. Report each doubt as a decision for the orchestrator; do not settle it yourself."

**A C step is briefed in two slices**, each a new agent call with a fresh context (a new `Agent` call, not `SendMessage` to the first agent). In plan 2 step 16, one `ledger` call ran 184 turns up to 366k context and took 76 % of the step's tokens (`.claude/skills/token-usage/results.md`).
- **Slice 1, the pure layers:** Domain and Application with their tests (state, rules, invariants, handlers, the model test).
- **Slice 2, the edges:** what touches storage, the Api or another context: the storage mapping, functions and composition, the raw-BSON, pinned-JSON and premise tests, and code removed from another context.
- Name the split in the step plan you show the developer. Where the step file's work does not divide this way, say how you split it instead; keep one call only for a step too small to split, and say so.
- Between the slices, read slice 1's diff against the decided block, and settle its doubts. Brief slice 2 with the step file, the slice 1 summary (files changed, decisions taken, the tests it added) and "build on the working tree; do not redo or restructure slice 1 unless a test forces it".
- One review covers both slices (section 3), after slice 2.

While it works:
- Never build or run tests yourself while an agent builds. Stop the app before an agent builds.
- A subagent can stop with "background work still running", and its later reports may not arrive. Check the working tree, the tests and the running processes yourself (`ps -ef | grep -iE "python|testhost|mongo|node"`), verify, and stop the agent.
- A subagent that stops at a usage limit keeps its work: resume it with `SendMessage` after the reset.

## 3. Check, then review

- **Read the agent's code yourself** and check it against the step's decided block. Read its fixes too: in plan 2 step 12, a fix for a coverage-check finding counted a skipped operation as an accepted repeat, which hid the same kind of gap elsewhere.
- A doubt the agent raises is a decision. Settle it, record it in the Result note as "refines the decided block", and have the reviewer check it.
- Do the docs sync (`finish-step`, item 8). Then, before the review, run `pwsh scripts/dev/verify.ps1` in the background: both builds, the **whole** suite, hygiene and Sonar. It must pass on the content that is reviewed. In plan 2 step 12, a contract change broke three pinned Web tests that only the full run caught.
  - Count tests from the runner's "total:" line, not from the agent's report.
  - If an unexplained failure appears, find the test in the runner's log; do not only note it.

**Handover.** Once the code is checked and the full suite is green, write a "Handover" block at the end of the step file. It is the session's state:
- what was built (files) and each decision taken during the step;
- the test total;
- what is left: the verification run, the review, the Result note, the PR.

Then stop and tell the developer: "Good point to `/compact`, or to start a new session with: *Continue step N from its handover note (skill run-plan-step, section 3)*." You cannot compact yourself. A new session reads the step file and `git diff --stat`, not the history. Replace the Handover block with the Result note at the end.

**Verification run, delegated.** Hand the end-to-end run and the hand mutations to the project's `test-writer` subagent (Sonnet; `.claude/agents/test-writer.md`, job 1). Its logs and screenshots then stay out of your context. The agent file holds the procedure, the rules and the report format, so brief it only with:
- "Job 1, the verification run", the step file and the scenario rows;
- the throwaway database name and the edge cases to try;
- the mutations to make (3 to 5, in the new code, each with the test project expected to catch it);
- the scripts of earlier steps to copy, if any.

Then open 2 to 4 key screenshots yourself (the main result at 360 px dark and 1280 px light, and any it flags), and read the stored journal summary it reports. A finding from the run is a fix for the implementer, as in a review. Never run the mutation harness while the reviewer is reading the files it edits.
- Run `code-reviewer` with the step file path and the branch. Tell it:
  - The output of `verify.ps1`; it does not repeat those checks.
  - Change no file until it has replied: its verdict counts only for the content it began with.
  - Give a verdict on each decision taken during the step.
  - Check the docs against the code and against each other.
  - No `git add` or `git add -N`.
  - No builds or test runs while you build.
- **CHANGES REQUIRED:** send only the CRITICAL and MAJOR findings back to the same agent with `SendMessage`, saying "the step file and the rules are unchanged; fix only these". Then review again.
- Escalate an implementer on sonnet to `model: "opus"` when the review reports a CRITICAL finding, or the same MAJOR finding twice.
- After a fix, run `verify.ps1` again before the next review: both gates are stale.
- After 2 fix rounds, stop and ask the developer.
- Fix MINOR findings too, or list them in the Result note. A fix after the approval needs both gates again.
- Stop each agent with `TaskStop` once its work is done or taken over. An agent that already completed answers "not running": that is fine. Before you report, and before committing, check that none is left running.

## 4. Close

- Write the Result note in the step file (see `finish-step`). If the previous step's merge note is missing, add it on this branch: "*Merged as PR #N (`sha`); CI green on the pull request and on `main` (N tests, N explicit skipped).*"
- Show the developer the summary: what was built, the review findings that are still open, and what was not verified.
- **No commit or push before the developer has reviewed and approved the change.** That approval also covers the steps below, unless the developer says otherwise:
  1. Check `git status` for files that do not belong. Make one conventional commit, with the attribution trailer.
  2. Set the step's status to `done` in the index table in the same commit, since it is merged with it.
  3. In a new command, push and open the pull request with `gh`. A hook checks both gates (`node .claude/hooks/gate.mjs status`). The body ends with the Claude Code line.
  4. Wait for green CI, then report that the pull request is ready, with its address and the title and description for the merge commit, each in its own code block to paste. The developer merges it, with a merge commit; a hook blocks `gh pr merge`.
     - If a job fails before the build because the MongoDB container did not start, re-run the failed job.
     - If a test fails on `main` that passed on the PR, find the cause before calling it flaky.
  5. After the merge, delete the branch on GitHub and locally, and pull `main`.
  6. Confirm that CI passes on `main` and ran the full test count (`gh run view <id> --log | grep "total:"`).
- The step's token usage is recorded at the start of the next step (section 1), once this session has ended.
- Stop after each step. Do not start the next one without the developer's word.
