# FinTrack development workflow: plan

Status: approved 26 Dec 2026. This plan changes how agents build FinTrack, not the app. It runs next to phase 2, between steps 31 and 31b.

## Context

Phases 0 to 2 were built with project agents, step files, path rules, skills and guard hooks. What is missing is a real orchestrator role, gates that are enforced and not only described, a review of plans, and a run that ends in a pull request without waiting for the developer.

What the token log says (29 sessions, 20 to 26 Dec 2026; `.claude/metrics/`, local and not committed):

| Finding | Consequence |
|---|---|
| The main session is 47 % of all cache reads. It starts at about 65k tokens, a subagent at about 20k; that difference alone is about 15 % of all cache reads | An orchestrator with few tools and its own prompt is the largest saving |
| The median context before the first delegation is 120k | A script, not the model, gathers a step's context |
| `test-writer` is about 18 %; it writes its check and mutation scripts again in each step | A shared harness in the repository |
| `code-reviewer` is about 5 % | It stays on Opus; no more review layers |
| `scaffolder` and `debugger` did not run in these sessions | These roles go |

## Decisions

- **W-A Autonomy up to an open pull request.** After step W3 the orchestrator commits on the step branch, and pushes and opens the pull request once the gates pass. The developer reviews the pull request and is the only one who merges. Until W3 is merged, the developer reviews before any commit.
- **W-B Eight project agents,** no global ones, so that the work is the same on any machine:

| Agent | Model | Role |
|---|---|---|
| `orchestrator` (W3) | Opus | Coordinates, decides, writes Result notes and docs; never edits `src/` or `tests/` |
| `planner` | Opus | Modes stage, drift and rescope; writes only in `docs/` |
| `plan-reviewer` | Opus | Checks a stage plan or a C step before code is written; read-only |
| `ledger` | Sonnet, Opus for C | Journal entries, rules, invariants, replayed state, ledger storage and migrations |
| `backend-implementer` | Sonnet, Opus for risky steps | All other back-end work |
| `frontend-implementer` | Sonnet | The Web app |
| `tester` (until plan 2c step 2: `test-writer`) | Sonnet | End-to-end runs, mutations, later tests |
| `code-reviewer` | Opus | Reviews the change; repeats no check |

  - `ledger` and `backend-implementer` stay apart: the ledger recipe is then always in the context where a mistake corrupts financial history, and does not depend on a skill being loaded.
  - Debugging is the skill `fix-bug`, used by the area's agent.
- **W-C The orchestrator is the main session** (`claude --agent orchestrator`), not a subagent. A subagent cannot ask the developer, and the list of agents it may start is ignored.
- **W-D A script runs the checks,** not an agent: it costs no tokens and cannot misreport.
- **W-E One owner per check** (skill `finish-step`, "Who does what"). From W2, a change after the review makes the review stale.
- **W-F Two fix rounds:** the first by the same agent, the second by a fresh one on Opus; then `planner` (rescope), and the developer decides. In force from W3.
- **W-G State stays in the step files.** No separate progress or blocked files; "blocked" becomes a step status.

## Target workflow

```
claude --agent orchestrator  ->  /run-plan-step NN
 0 Preflight (script)  previous PR merged, main green, dependencies done, not blocked, branch, step context
 1 Premise check       does the step still match the code?  no -> planner (drift)
 2 Implement           ledger | backend-implementer | frontend-implementer, in slices
 3 Verify (script)     Debug and Release build, whole suite, hygiene, Sonar -> gate record
 4 Validate            code-reviewer and the end-to-end run in parallel, then hand mutations
 5 Close               Result note, commit, push, PR with evidence, wait for CI
 6 Developer           reviews the PR and merges
```

A new stage: `planner` -> `plan-reviewer` -> at most two revisions -> the developer approves.

## Steps

Each step is one branch `workflow/NN-name` and one pull request.

| # | Step | Depends on | Status |
|---|---|---|---|
| W1 | Roles and rules (guidance only) | - | done |
| W2 | Enforced gates | W1 | done |
| W3 | Orchestrator | W2 | done |
| - | Pilot: plan 2 step 31b with the new workflow, then a retrospective | W3 | done |
| - | Second run: plan 2 step 32 in the terminal, with a retrospective | pilot | done; P7 to P14 made |
| W4 | Shared verification harness, before plan 2 step 32b | pilot | done |
| W5 | CI, after plan 2 step 32d and before step 33 | pilot | done |

### W1. Roles and rules
- New: `backend-implementer`, `plan-reviewer`, the skill `fix-bug`, `.claude/rules/shell.md`.
- `planner` gets its modes. The other agents lose the checks that belong to someone else, and `MultiEdit`, which is no longer a tool. `maxTurns` comes from the token log, above the longest useful run.
- `CLAUDE.md`, CONVENTIONS, DECISIONS and the pending steps name the new agents. Finished steps stay as they are.
- **Done when:** no pending step and no guidance file names a removed agent; both new agents start; the hook self-test passes.

### W2. Enforced gates
- `scripts/dev/verify.ps1`: the build, test, hygiene and Sonar items of `finish-step` in one command, with a short verdict and the path of the log. It also looks for secrets and financial data, because a pull request is public as soon as it is open.
- `.claude/hooks/gate.mjs`: keeps results in `.claude/state/` (ignored by git), tied to a hash of the working tree without `docs/plans/`. A changed file makes a gate stale.
- Hooks in `.claude/settings.json`:
  - the reviewer's verdict is recorded when it stops; a missing verdict line sends it back, and files changed during the review make it invalid;
  - `git push` and `gh pr create` need a fresh check and a fresh review (a change only in `docs/plans/` is exempt); no subagent runs git writes; nobody runs `gh pr merge`; the orchestrator cannot edit code;
  - one log line per agent run and per gate; the token log's hook moves here from the local settings.
- The hooks prevent mistakes. The boundary is the ruleset on `main`.
- **Done when:** `test-hooks.mjs` covers a push without gates, a stale gate, a review without a verdict, a git write by a subagent, a merge and a docs-only push; a test that fails on purpose makes `verify.ps1` fail.

### W3. Orchestrator
- `.claude/agents/orchestrator.md`: the loop, the escalation, and when to ask the developer (stored data, a contract's meaning, a visible design rule, a package, a conflict with the spec).
- `scripts/dev/step-context.mjs <step>`: checks the preflight and prints the step, the decisions it names, and the previous step's merge and token data.
- `scripts/dev/workflow-report.mjs <branch>`: prints one step's run from the local logs (`.claude/metrics/events.jsonl` and `sessions.jsonl`): the agents that ran, review rounds, verdicts, failed checks, blocked pushes, time and tokens. No model is needed for it, and it gives the pilot's measures.
- `run-plan-step` is written again around the workflow above, and only the developer starts it. The Handover block stays.
- `.github/pull_request_template.md`: what was built, gates, verdict, mutations, not verified, decisions for the developer. When it is ready to merge, the orchestrator also gives the developer the title and description for the merge commit, ready to paste.
- `CLAUDE.md` gets the new commit rule (W-A). The developer removes a local permission setting that asks before each commit and push, if there is one.
- **Done when:** a dry run on a throwaway branch gets up to the push; the session starts smaller, can ask the developer, and cannot start an agent outside its list; the report shows the run of W2 (`workflow/02-gates`). Whether the VS Code chat can run as a custom agent is tested; the terminal is the documented way.
- **Result (26 Dec 2026):**
  - **Built:** the agent, the two scripts (with tests in the hook self-test, which CI runs), the skill in six phases, the pull request template, the commit rule. The role, the agents' models, the escalation and what to ask are in `orchestrator.md`; the procedure is in the skill, which also works in a normal session.
  - **Settled:** `step-context.mjs` prints nothing but the preflight when that fails, and marks what GitHub did not answer with "?". The commit rule covers only steps started with `/run-plan-step`; other work still waits for the review. The end-to-end run goes next to the review, the hand mutations after the approval, because they change files.
  - **Verified:** a dry run of an invented step in a clone with a local bare repository as its remote (nothing reached GitHub): preflight, `backend-implementer`, `verify.ps1` (5140 tests), review, three hand mutations, Result note, commit and push through the gates, in 11 minutes. The orchestrator's context was 28k at the start and 35k at the first delegation. A normal session in the same clone starts at 43k.
  - Two agents outside the list were refused ("not found"). The hook stopped the orchestrator's edit in `src/`. The report shows the run of W2: four review rounds, two failed checks.
  - **VS Code:** the extension has no setting for an agent. Its own program, started the way the extension does, runs as the orchestrator with `"agent": "orchestrator"` in the settings, and can ask the developer. That setting would change every chat of the project, so the terminal stays the way.
  - **Found in review:** APPROVE with four MINOR findings, all fixed: tests that a wrong "ok" could pass, a merge note that claimed the pull request's CI without a look, the first commit missing in the commit rule, a wrong comment.
  - **Not verified:** the chat window itself, the memory tools in the orchestrator's session, a fix round, a handover, and the pull request and CI phases. The pilot covers the last two.

### Pilot: plan 2 step 31b

| Measure | Before | Target |
|---|---|---|
| The orchestrator's context at the start | 65k | under 35k |
| Context at the first delegation | 120k (median) | under 80k |
| Total cache reads | 25.4M and 33.9M (steps 22 and 24) | no higher |
| Stops that need the developer before the pull request | at least 1 | 0, unless a real decision comes up |
| Findings by the developer that the gates missed | not measured | recorded, and each turned into a check |

A gate that only costs time is removed.

**Result (26 Dec 2026, PR #139, session `c8cb4429`).** The step went from `/run-plan-step 31b` to an open pull request with green CI in about two hours, in one session, without a handover. The developer merged it without asking for changes.

| Measure | Result | Target met |
|---|---|---|
| The orchestrator's context at the start | 44k (28k in the dry run of W3) | no |
| Context at the first delegation | 75k | yes |
| Total cache reads | 24.4M; the main session 6.7M of it (28 %; step 28: 48 %) | yes, just |
| Stops that need the developer | 1: the bug in `verify.ps1` (a gate that looks wrong is theirs to decide) | yes |
| Findings by the developer that the gates missed | none reported at the merge | yes |

What each check found:

| Check | Time | Cache reads | Found |
|---|---|---|---|
| `verify.ps1` | 3 to 6 min a run, 3 runs | - | No fault in the code; the first run crashed on its own bug |
| `code-reviewer`, two rounds | 3 min and 39 s | 1.2M | One MINOR: a sentence in the step file |
| End-to-end run and recheck | 40 and 7 min | 8.6M | The step's one real fault: on low phone screens the bottom navigation covered the end of an open list |
| Hand mutations | 6 min | 0.2M | Nothing: 5 of 5 caught |

- **Every gate stays.** One step is too little to remove one, and the two that found nothing in the code are the cheapest.
- **What worked:**
  - Slices with fresh agents and a settled list of decisions in each brief: no fix round for the back end, and no agent had to be replaced.
  - The script for the step's context, and the docs written while the Web agent worked.
  - The mutations by a fresh agent with exact instructions (0.2M).
- **What did not:**
  1. **`verify.ps1` had never run with Sonar findings.** It crashed while printing them, so it could not record a pass (fixed in PR #139). No test covered that path. The crash is not in the log either: the report shows two runs and no failure.
  2. **A doubt was passed on instead of settled.** The Web agent had reported that the navigation's level might cover a list. The orchestrator sent that to the browser run, although the two levels are a lookup in the CSS. It cost a second `verify.ps1`, a second review and a recheck.
  3. **The end-to-end run is now the largest part** (35 % of the cache reads, more than the main session) and set the pace for 40 minutes. The agent wrote its scripts again; that is what W4 is for.
  4. **The report shows runs that are none:** 12 rows "orchestrator, no start logged". They have no transcript and stop seconds after the orchestrator's replies, so they are probably helpers of Claude Code that carry the session's agent name.
  5. **The exit code of `verify.ps1` was lost** behind a pipe to `tail`: the failed run was reported as "exit code 0". Only its text and the gate's state showed the failure.
  6. **A new property test was flaky** in its check that it is not empty. The next slice found it by chance.
  7. **The start is above the target.** Not measured which part of the 44k is the skill, the memory notes, the connectors' instructions or the editor.

**Changes that follow from it.** The developer approved P1 to P5 on 26 Dec 2026, and they are made in the same change as this result; P6 is open.

| # | Change | Where | Answers |
|---|---|---|---|
| P1 | A test that runs `verify.ps1`'s Sonar step with findings; a crash is recorded as a failed run. A change to `verify.ps1` alone now runs the self-test too | `verify.ps1`, hook self-test | 1 |
| P2 | Leave out `agent-stop` events of the main session's own agent type | `gate.mjs` and, for older logs, `workflow-report.mjs` | 4 |
| P3 | "Settle every doubt that a look at the code can answer before phase 3; only what needs a running app goes to the end-to-end run" | skill `run-plan-step`, phase 2 | 2 |
| P4 | "Run `verify.ps1` without a pipe, and read `gate.mjs status` after it" | skill `run-plan-step`, phase 3 | 5 |
| P5 | A new property test with a check that it is not empty runs 20 times before it is reported | `.claude/rules/tests.md` | 6 |
| P6 | Start the next step in the terminal without the connectors it does not need, and compare the context at the start | the developer | 7 |

W4 stays before step 32b, as planned, and its `e2e-session.ps1` and check helpers come first: they aim at the largest cost. The final token figures come from the log at the next step's start; the ones here were taken from the transcript after the merge.

### Second run: plan 2 step 32, in the terminal

**Result (26 Dec 2026, PR #141, session `ae0a1d30`).** A step of another kind: mutation testing, with no production code and no end-to-end run. It went from `/run-plan-step 32` to an open pull request with green CI in 3 h 15 min, in one session started with `claude --agent orchestrator`. The developer merged it without asking for changes. It ran on Opus and Sonnet 5.5, the pilot on 5.6, so small differences in tokens mean little.

| Measure | Pilot (31b) | Step 32 | Target met |
|---|---|---|---|
| The orchestrator's context at the start | 44k | 44k | no |
| Context at the first delegation | 75k | 69k | yes |
| Total cache reads | 24.4M | 33.9M up to the final report, 35.3M in all; the main session 13.9M of the 33.9M (41 %) | no |
| Stops that need the developer | 1 | 2: the go-ahead for Stryker, which its skill demands, and low memory (10 min of waiting together) | yes, both were theirs to decide |
| Findings by the developer that the gates missed | none | none at the merge; this retrospective found one (1 below) | no |

Where the time went: Stryker 84 min (19 of them lost when it was stopped), the survivors 40, the replay timing 21, `verify.ps1` 14, waiting for the developer 10, the hand mutations 8, the review 4.

What each check found:

| Check | Time | Cache reads | Found |
|---|---|---|---|
| Stryker and the survivors | 124 min | 11.7M (five `test-writer` calls) | 59 missing tests, and a test fake that hid the order of the reports; no fault in production code |
| `verify.ps1` | 7, 4 and 3 min | - | Two Sonar findings in the new test code |
| `code-reviewer`, two rounds | 4 min and 13 s | 3.7M | Two MINOR: wrong facts in the audit. It did not see 1 below |
| Hand mutations | 8 min, 6 of them the clean rebuild | 0.4M | Nothing: 4 of 4 caught |

- **What worked:**
  - The terminal: the same start, the same gates, and questions to the developer work.
  - The survivors in small jobs, one project group each, with a result file that fed the next brief.
  - The orchestrator settled the doubts itself: it read the change to the shared fake and checked an "equivalent" that rested on an assumption. It also corrected an agent's count of new tests (18, not 15).
  - The pilot's fixes: `verify.ps1` printed its Sonar findings and recorded the pass, its exit code was kept, and the report shows no false agent runs.
- **What did not:**
  1. **The record claims more than was done.** The audit, the step file, the pull request and the merge commit say that every candidate mutant was applied by hand. The agents' reports say otherwise: about 50 were judged by reading only (most of the equivalent ones in Budget, and ten that got a new test), and many others were applied in batches, so which test catches which mutant was partly reasoned. The orchestrator had noted some of this in its own result files and still wrote "every". No test is known to be wrong.
  2. **The handover rule was not followed.** The skill says to stop after phase 3 when the context is over about 150k. It was 177k, and the orchestrator went on without a word. The 30 turns after it read 5.7M; from a fresh session they would have cost about 2M (an estimate). Nothing shows the orchestrator its context size, so the rule depends on a guess.
  3. **An agent's "out of budget" was believed.** The first survivor job gave up after about 15 of its 90 turns, for a reason the log does not show. It then went on by itself and was fixing its compile error when the orchestrator stopped it and started a fresh agent. The loss was small (0.8M), but the final report repeats the wrong reason.
  4. **The orchestrator read the survivor lists itself.** Lists, earlier audit and classification took its context from 92k to 124k before the first survivor job, and every later turn paid for that.
  5. **The hand mutations repeated finished work.** Three of the four had already been applied in the survivor jobs, and the fourth was a variant on a line tried before.
  6. **Two corrected facts in a document cost a full build and test run** (3 min) and a second review, because the audit is outside `docs/plans/`.
  7. **Memory was not checked before Stryker.** 327 leftover test databases and 1 GB of free memory came to light only after Claude Code had stopped the run. The skill `mutation-testing` now says to check both first (PR #141).
  8. **All four finished survivor jobs ran into the same two hooks** (`git checkout --`, inline Python) and undid their mutations with a reverse `sed`. That is what `mutate.mjs` in W4 is for.
  9. **A finding was not passed on.** After the final report the developer asked about a bug that an agent had mentioned at the start. It was probably a crash in the new timing test, already fixed, but no message had said so.

**The start (P6).** The terminal alone changes nothing: 43.8k against 44.2k in the editor. The connectors were loaded in both, so P6 as written is still not tested. Their instructions are only about 8k characters, though (without their tool definitions, which the log does not show). The list of skills has 22k, the `CLAUDE.md` files and rules 22k, and this skill 7k. The 28k of the W3 dry run was no fair measure: its clone loaded 3.5k characters of instructions and no memory notes. The target of 35k rests on it.

**Changes that follow from it.** The developer approved all of them on 26 Dec 2026, and they are made on the same branch as this result.

| # | Change | Where | Answers |
|---|---|---|---|
| P7 | Correct "every candidate was applied by hand" to what was done: alone, in a batch, or by reading | `test-audit.md`, step file 32 | 1 |
| P8 | Each survivor is reported as "applied alone", "applied in a batch" or "by reading", and the Result note takes its wording from that. The reviewer gets the agents' result files and checks the claims of verification against them | skills `mutation-testing` and `run-plan-step`, phase 4 | 1 |
| P9 | Show the session's context size when `verify.ps1` has ended, so that the handover rule has a number | `gate.mjs`, skill `run-plan-step`, phase 3 | 2 |
| P10 | An agent that stops early: compare its turns with `maxTurns`, and let it go on with `SendMessage` before a fresh one starts | `orchestrator.md` | 3 |
| P11 | An agent does the first classification of the survivors; the orchestrator gets the counts and the doubts | skill `mutation-testing` | 4 |
| P12 | No separate hand mutations in a step that applied Stryker's survivors by hand | skill `finish-step`, item 2 | 5 |
| P13 | `verify.ps1` leaves out builds and tests when only documents changed since a pass on the same code. This loosens a gate, so "documents" are only `docs/`, and `*.md` in the root and in `.claude/`; every other file counts as code | `verify.ps1`, `gate.mjs`, hook self-test | 6 |
| P14 | The final report names each fault that an agent met and fixed on the way, in one line | skill `run-plan-step`, phase 5 | 9 |

The merge commit and the pull request keep the wrong sentence of 1. W4 stays next, before step 32b, and `mutate.mjs` should also take a batch, report each mutation on its own and restore the files itself (1 and 8).

### W4. Shared verification harness
- `e2e-session.ps1 start|stop` (a generated `fintrack_e2e_*` name, waiting, clean-up) and a module of check helpers in the skill `e2e-run`.
- `mutate.mjs`: takes a list of mutations, checks that each matches once, runs its test and always restores the file.
- Plan 2 steps 32b to 32d still build the regression suite; what they change in the skills and in `test-writer` is brought in line with this plan.
- **Result (27 Dec 2026):**
  - **Built:** in the skill `e2e-run`: `e2e-session.ps1` (start, status, stop), `checks.mjs` (Api, checks, seeds, stored documents, screenshots, a contact sheet) and `browser.mjs`, which `screenshot.mjs` now also uses. `scripts/dev/mutate.mjs`. Their self-tests are sections of `test-hooks.mjs`, which CI runs on Linux. The skills, `test-writer` and steps 32b to 32d name the new scripts.
  - **Settled:**
    - `mutate.mjs` works on a copy of the working tree in the temp folder, not on the repository with a restore: a killed run leaves nothing in `src/`, the gates stay valid, and the clean rebuild (6 of the 8 minutes in step 32) is not needed. Each mutation is applied alone after a baseline run, and "caught" needs a failed test, not only an exit code. It also takes files in `tests/`, which step 32b needs.
    - `e2e-session.ps1` generates the database name, and no parameter can choose one. It proves that the Api is on that database before it reports success. `stop` stops the app before it drops, and drops nothing when it cannot stop the app.
    - The check helpers are in Node, not PowerShell, because the browser driver is.
  - **Found in review:** `start` could not work on Linux (its arguments were split wrongly), a check that failed after `finish()` still left "all passing" and exit 0, and an earlier version of this note claimed too much; all three fixed. Two MINOR, also fixed: `status` did not check the MongoDB address, and two mutation runs could take over the same dead lock (the system now holds the lock).
  - **Verified, on Windows and on the final scripts:** a real session with a seed script, a refused second start, and a start killed half-way followed by `stop`. Six real mutations in Domain, Infrastructure and Web, with a warm copy: 4 caught, 1 survived, 1 did not compile, as intended; `git status` unchanged. Before the review fixes: the skill's example (start 84 s, 13 checks), the same mutations with a new copy (284 s), and all 11 test projects in the copy.
  - **Not verified:** a real session and real mutations on Linux (the self-tests pass there, in the CI of PR #143); `-LiveRates` against the real service; Ctrl+C in both scripts; a real `dotnet` tree stopped by the time-out, and a real test process left by a killed mutation run (both tested with a stand-in). `mutate.mjs` does not run on macOS. Whether an end-to-end run gets cheaper shows in the next step that has one (31b: 40 minutes, 8.6M cache reads).
  - **Open (MINOR), fixed in W5:** after a hard kill of `mutate.mjs` during a build, that `dotnet build` can go on for some seconds and write a mutated DLL into the copy. Until this is fixed: wait until it has ended, then run with `--clean`.
  - **Cost:** the hook self-test takes about a minute and a half on Windows. It runs only when `.claude/` or a script in `scripts/dev/` changed.

### W5. CI
- A check of the guidance files: valid frontmatter of agents and skills (Claude Code ignores unknown fields without a word), the agent names in pending steps exist, links resolve.
- A failed weekly job opens or updates one GitHub issue, without AI.
- GitHub settings, by the developer: `Publish` and the `Analyze` jobs of CodeQL are required, and branches are deleted on merge (all in place, checked 27 Dec 2026).
  - The check `CodeQL` is required too, since 30 Dec 2026. The `Analyze` jobs only show that the scan ran; `CodeQL` fails on a new alert. On PR #143 it was red while every required check was green.
- `mutate.mjs` (open from W4): after a hard kill during a build, that `dotnet build` can go on and write a mutated DLL into the copy. The script records the process ID and the start time of its running `dotnet` call, and the next run stops that process tree before it begins, only if both match. With a self-test.
- **Result (29 Dec 2026):**
  - **Built:** `scripts/dev/guidance-check.mjs`, a step of the required job `Build and test` and a part of every `verify.ps1` run; `scripts/dev/weekly-issue.mjs`, the last job of the weekly run; in `mutate.mjs` the record of the running `dotnet` call. The self-tests are sections of `test-hooks.mjs`.
  - **Found by the check:** one fault. The description of the skill `finish-step` held an unquoted `: `, which is invalid YAML; it is reworded.
  - **Settled:**
    - The guidance check reads the YAML strictly and accepts only the forms these files use. The known fields and tools are lists in the script, taken from the Claude Code documentation of 29 Dec 2026, so a new field needs a line there.
    - Only pending steps have their agents checked: finished ones are history. Links are checked in every `*.md`, with their `#fragments`.
    - The issue is reported from `main` only. A job that ran out of time counts as failed, a run cancelled as a whole does not. While the issue is open, a later failure adds a comment. Nothing closes it: the developer does, when the cause is fixed.
    - `mutate.mjs` on Windows: when node is killed, the system ends its `dotnet` child too, but not what that child started, such as a compiler. The recorded process is then gone, and the match that allows a stop with it. So the next run stops the tree only if ID and start time match, and otherwise waits up to a minute for what the call left, then refuses.
  - **Found in review:** APPROVE with three MINOR findings, all fixed: on Windows a record from before a restart could make every run wait for a stranger; the self-test kept the IDs of ended processes and could stop another one; the header of `mutate.mjs` claimed a stop where it mostly waits. CodeQL then raised one alert on the pull request (#150): HTML tags were removed from a heading in one pass. It could do no harm there, and is fixed.
  - **Verified:** the self-tests of all three parts on Windows and on Linux (609 checks in the CI of PR #150). The new checks of `mutate.mjs` fail without the fix. One real mutation run was killed during its build; the next run repaired the copy and caught the mutation. The bot filter and the job list of the weekly script were tried against the real GitHub API, reading only.
  - **Not verified:** a real issue (the first failed weekly run on `main` shows it); a real `dotnet` build that outlives the killed run, since nothing was left in the one tried (a stand-in covers it); the refusals after a minute. On Windows, a process whose parent inside the tree has ended too cannot be traced and is not waited for. A shutdown with Fast Startup does not count as a restart, so an old record can survive it; the refusal then names the file to delete.
  - **Cost:** the hook self-test now takes about two and a half minutes on Windows.
  - **Open (MINOR):** for a heading with nested tag-like text (`<<b>i>`) the check probably expects another anchor than GitHub gives; no real heading has that form.
  - **Settings:** the check `CodeQL` is required on `main` since 30 Dec 2026, set after the merge of PR #150 at the request of the developer. Only results of GitHub code scanning count for it.

## Deferred, no date

- **AI review of pull requests in CI.** It would need a Claude token stored in GitHub, which the developer does not want. No workflow, secret or placeholder is added. It is taken up only if the developer asks.
- Parallel worktrees: an experiment for after the pilot.
- Other models for the agents: they stay as in W-B (the developer, 26 Dec 2026).
- Deployment stays in phase 6.
