# Step 2. Agents, shared checklist and the plan-step workflow (M)

Status: todo. Branch: `stage-2c/02-agents-and-workflow`. Plan: [stage 2c](../stage-2c-plan.md).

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
