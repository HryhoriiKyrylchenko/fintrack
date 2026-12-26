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
| `test-writer` | Sonnet | End-to-end runs, mutations, later tests |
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
| W3 | Orchestrator | W2 | todo |
| - | Pilot: plan 2 step 31b with the new workflow, then a retrospective | W3 | todo |
| W4 | Shared verification harness, before plan 2 step 32b | pilot | todo |
| W5 | CI | pilot | todo |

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
- `run-plan-step` is written again around the workflow above, and only the developer starts it. The Handover block stays.
- `.github/pull_request_template.md`: what was built, gates, verdict, mutations, not verified, decisions for the developer. When it is ready to merge, the orchestrator also gives the developer the title and description for the merge commit, ready to paste.
- `CLAUDE.md` gets the new commit rule (W-A). The developer removes a local permission setting that asks before each commit and push, if there is one.
- **Done when:** a dry run on a throwaway branch gets up to the push; the session starts smaller, can ask the developer, and cannot start an agent outside its list. Whether the VS Code chat can run as a custom agent is tested; the terminal is the documented way.

### Pilot: plan 2 step 31b

| Measure | Before | Target |
|---|---|---|
| The orchestrator's context at the start | 65k | under 35k |
| Context at the first delegation | 120k (median) | under 80k |
| Total cache reads | 25.4M and 33.9M (steps 22 and 24) | no higher |
| Stops that need the developer before the pull request | at least 1 | 0, unless a real decision comes up |
| Findings by the developer that the gates missed | not measured | recorded, and each turned into a check |

A gate that only costs time is removed.

### W4. Shared verification harness
- `e2e-session.ps1 start|stop` (a generated `fintrack_e2e_*` name, waiting, clean-up) and a module of check helpers in the skill `e2e-run`.
- `mutate.mjs`: takes a list of mutations, checks that each matches once, runs its test and always restores the file.
- Plan 2 steps 32b to 32d still build the regression suite; what they change in the skills and in `test-writer` is brought in line with this plan.

### W5. CI
- A check of the guidance files: valid frontmatter of agents and skills (Claude Code ignores unknown fields without a word), the agent names in pending steps exist, links resolve.
- A failed weekly job opens or updates one GitHub issue, without AI.
- GitHub settings, by the developer: `Publish` and the CodeQL jobs become required, and branches are deleted on merge.

## Deferred, no date

- **AI review of pull requests in CI.** It would need a Claude token stored in GitHub, which the developer does not want. No workflow, secret or placeholder is added. It is taken up only if the developer asks.
- Parallel worktrees, and an orchestrator on Sonnet: experiments for after the pilot.
- Deployment stays in phase 6.
