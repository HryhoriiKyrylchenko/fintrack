# Step 2. Agents, shared checklist and the plan-step workflow (M)

Status: done. Branch: `stage-2c/02-agents-and-workflow`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E22](decisions.md#e22), [E23](decisions.md#e23).

- **Agent:** `backend-implementer` (the scripts, hooks and their tests); the guidance files by the orchestrator; the connectors by the developer
- **Depends on:** 1
- **Goal:** every later step runs with the right names, less reading and a smaller start.

## What we do

1. **Rename** the agent file to `tester.md` with `name: tester`, and change every live mention: `orchestrator.md`, `planner.md`, `finish-step`, `mutation-testing`, `run-plan-step`, `CLAUDE.md`, `test-workflow.mjs`, `workflow-plan.md` where it describes the present. Change the Agent fields of **every pending step of stage 2c**, in the index and in the step files. Finished step files, `results.md` and old logs keep the old name. `workflow-report.mjs` and `token-usage.mjs` count both names as one agent.
2. **Agents brought up to date:** `code-reviewer` covers Accounts (`AccountsState`, `AccountsModelTests`, `account.*`); `frontend-implementer` looks in both contexts' contracts and has the real menu order (from `NavigationItems.cs`); `planner.md` no longer expects an Investments specialist; `plan-reviewer` says that every C step is reviewed once before code.
3. **`.claude/rules/entry-types.md`:** the one list of what a new entry type touches, with a section each for Budget and Accounts, and `paths` for `src/Budget/**/Journal/**` and `src/Accounts/**/Journal/**`. `ledger.md`, `code-reviewer.md` and `backend.md` link to it and lose their copies.
4. **`guidance-check.mjs`:** names in backticks in agents and rules must exist (E23). Clean up what it finds.
5. **`run-plan-step`** (E22): phase 1 calls `plan-reviewer` for every C step; phase 2 says when to slice and what to read; the Handover block is replaced after every slice and phase and works in the middle of a phase; hand over before a break of more than an hour. `orchestrator.md`: "What you do yourself", "Keep your context small". `finish-step`: the last step of a stage also updates the agents.
6. **Smaller start:** list the skills and connectors that load in a session of this project. Propose to the developer which go. Skills: `skillOverrides` in `.claude/settings.json`. Connectors: the developer turns them off with `/mcp`.

## The self-test covers

- `test-guidance.mjs`: a pending step with the old agent name fails; a path in an agent file that does not exist fails; a type that does not exist fails; a placeholder path, a listed exception and a name in a finished step pass.
- `test-workflow.mjs`: runs under both names are one line in the report.

## Done when

- `node .claude/hooks/test-hooks.mjs` and `node scripts/dev/guidance-check.mjs` pass.
- `git grep -n "test-writer"` finds only finished steps, `before-phase-3.md`, decisions.md, logs, and the lines that join the two names.
- The Result note has the size of a new session's first context before and after, in tokens.

## Decided with the developer

- **Skills** (1 Jan 2027, with the measured sizes): of the bundled skills listed to Claude, `update-config`, `security-review` and `claude-api` stay, the other 14 are `off`; all 15 skills synced from claude.ai are `off`. The docs say that an agent which needs one asks for it.
- **Connectors:** offered, not answered, so nothing changed. Turning them off stays the developer's action (`/mcp`).

## Decided during the step

1. `guidance-check.mjs` has a second short exception list, for paths (E23 names one for type names only): two forms of a name (`NN-short-name.md` and the branch form) and two files that an end-to-end run writes. None of them is a repository path.
2. A path may start at any folder of the tree, because the guidance writes `Plans/PausePlan.cs`. An ignored path counts as present. Commands, PowerShell `[type]::member` and tool names of Claude Code are not read for type names.
3. "One line in the report" is read as: both names show as `tester`, and a run that starts under one name and stops under the other is one run. Separate runs stay separate lines.
4. `entry-types.md` also lists the silent places, where an unknown type does not throw, and the Web's journal line; the old copies had neither.
5. `code-reviewer` keeps its own short list for a new command, because `entry-types.md` is about entry types.

## Result (1 Jan 2027)

- **Built:**
  - The agent `tester` (before: `test-writer`) in every live guidance file and every pending Agent field; `workflow-report.mjs` and `token-usage.mjs` count both names as one agent.
  - `.claude/rules/entry-types.md`, the one list of what a new entry type touches; `ledger.md`, `code-reviewer.md` and `backend.md` link to it.
  - `guidance-check.mjs` checks paths and PascalCase names in backticks in agents and rules, with cases in `test-guidance.mjs`.
  - `run-plan-step`, `orchestrator.md`, `finish-step` (E22); the agents brought up to date (E23); CLAUDE.md and CONVENTIONS.
  - `skillOverrides` in `.claude/settings.json`: 14 bundled and 15 synced skills are off.
- **First context of a new session:** 33,856 tokens before, 28,376 after (5,480 less, 16 %). One CLI run each, `claude -p "Reply with the one word ok." --agent orchestrator --output-format json`; input, cache writes and cache reads added up. Not measured in VS Code, where step 1's two sessions started at about 45k. Turning off the claude.ai connectors as well would save about 1.3k more (32,568 with that setting alone); nothing was changed there.
- **Found in review:** two rounds. The first was CHANGES REQUIRED, both findings in `entry-types.md`.
  - MAJOR: it left out silent places, the three report handlers and the lists of `JournalEntryDependencies`. A `Move` (step 12) would have counted in the balance and been missing from the reports.
  - MINOR: the test it asked for did not reach every place marked "throws".
  - Both are fixed. The orchestrator's search of `src` added the switch of `BudgetState` that builds the plans, and the amount and sign in `JournalRow`. The second round was APPROVE without findings.
- **Verified:** `verify.ps1` passed on content `b2f211502074`: hygiene clean, guidance 0 findings, 611 of 611 hook checks. The implementer reported that it broke 24 rules of the scripts one at a time, in a copy outside the repository; the first round missed two, and after the fixtures were extended all 24 were caught. Nobody repeated that.
- **Not verified:** builds, tests and Sonar locally, because no code differs from `main` (CI runs builds and tests). No end-to-end run and no run of `mutate.mjs`, because no app code changed. The scripts on Linux before CI.
- **Known limits of the name check:** a name passes if it stands anywhere in a `.cs`, `.razor` or `.csproj` file, comments and tests included; a path without an extension and without a "/" at its end is not checked when its first part is misspelt; `git check-ignore` also reads a developer's global ignore file.
- *Merged as PR #156 (`e60b1e7`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
