---
name: run-plan-step
description: Run one FinTrack plan step from the preflight to an open pull request with green CI. Only the developer starts it, best in a session started with `claude --agent orchestrator`.
argument-hint: "[step, such as 31b]"
disable-model-invocation: true
---

# Run plan step $ARGUMENTS

Your role, the agents with their models, the escalation and the list of what to ask the developer are in `.claude/agents/orchestrator.md`. If this session was not started as that agent, read the file now and follow it.

Do not wait for the developer between these phases, unless that list says so. Stop when the pull request is open and green, or when the step is blocked.

## 0. Preflight

`node scripts/dev/step-context.mjs <step>` prints the preflight, the step file, the decisions it links, the stage's rules, and the previous step's merge note and token block. If it fails, tell the developer what is missing and stop. Settle a check marked "?" by hand, or ask.

- **On the step's own branch** the step has begun. Read the Handover block at the end of the step file and `git diff --stat main`, then go on where it says, which can be in the middle of a phase. If the tree holds more than the block says, the last session stopped early: trust the tree, and check the difference first. Without a Handover block, tell the developer what the branch holds and ask where to go on.
- **On `main`,** switch to the branch it names. Then record the previous step, if the output says something is missing, as the first commit `docs: record step N's merge and token usage`:
  - the merge note, at the end of that step's Result note;
  - the token block, under "Later steps" in `.claude/skills/token-usage/results.md`: fill in the step and its kind, shorten the agent names, leave out a session that worked on something else and only names the branch, merge the sessions of one step into one block, and write one line on what was learned, compared with a step of similar kind. "No ended session" is no reason to stop: say so in the pull request.

## Handover, in every phase

The step file ends with a block "Handover" while the step runs. **Replace it, never add to it,** after every slice and every phase, so that a session that crashes or stops early leaves its decisions behind, not only a diff. A few lines:
- what is done (files) and the last test total;
- each decision taken;
- what comes next: the phase, and the place in it if it is half done, such as "phase 2, slice 2 of 3" or "phase 4, fix round 1, findings 2 and 3 are open";
- what the next session needs from the scratchpad, copied: it does not have that folder.

The block is in `docs/plans/`, so it makes no gate stale.

**When to stop and hand over:** before a break of more than an hour, in any phase; and at the next good place once your context is over 150k tokens. That number is a guide, not a limit: finish a fix round that is almost done. Tell the developer the size and: "Start a new session with `/run-plan-step N`; it goes on from the handover."

## 1. Premise check

Check with Grep that the files, types and behaviour that the step names are still so. Then show the developer the step in a few lines: the slices, the agents, and your recommendation where there is a trade-off. Go on without waiting.

- The step no longer fits the code: `planner`, mode drift, with what you found.
- **A C step:** `plan-reviewer` checks the step file once, before any code is written, also after a drift. CHANGES REQUIRED: settle what the decisions already answer in the step file, send the rest to `planner` (mode drift), and have the changed step checked once more. M and R steps get no such check.
- A decision is the developer's: ask now, not in the middle. Record the answer under "Decided with the developer before the step".

## 2. Implement

Brief the agent with only what it needs:
- the step file, and the decision anchors that count for its part (`decisions.md#c13`);
- the results of earlier steps that it builds on, in a few lines;
- "Do the implementer's items of the skill `finish-step`. The full suite, the end-to-end run and the hand mutations are not yours."
- "Do not read the whole plan, `docs/DECISIONS.md` or earlier stage plans unless the step file sends you there."
- "Report each doubt as a decision for the orchestrator; do not settle it yourself."

**A C step runs in slices,** each a new agent call with a fresh context: first Domain and Application with their tests, then what touches storage, the Api or another context. Use the step file's own parts if it has them. After each slice, check what touches money rules or stored formats against the decided block, settle its doubts, and replace the Handover block. The next brief adds what the last slice built (files, decisions, tests) and "build on the working tree; do not restructure the earlier slice unless a test forces it". Do not split an M or R step, or a short C slice, to save tokens: short slices save nothing.

**What you read:** before the first delegation nothing but search results. Afterwards the code that touches money rules, stored formats or an agent's doubt, fixes of these included: a fix can hide the gap that it should close. `code-reviewer` reads the rest.

Before phase 3, settle every doubt that a look at the code can answer, also one about the UI (a z-index, a breakpoint). Only a doubt that needs the running app goes to the end-to-end run, as a scenario row.

## 3. Verify

1. Do the docs sync (`finish-step`, item 8).
2. Run `pwsh scripts/dev/verify.ps1` in the background, and nothing else that builds. It must pass on the content that is reviewed. Do not pipe its output: a pipe hides the exit code. When it ends, read `node .claude/hooks/gate.mjs status`; only that shows that the pass was recorded.
3. A failure goes to the agent that owns the code, with the log's path. Find the cause of a failure that nobody can explain; do not run it again until it passes.

4. Replace the Handover block. Over 150k tokens (`verify.ps1` and `gate.mjs status` print the size of your context), hand over here.

## 4. Validate

Run these two at the same time. Neither changes a file in the repository, and nobody edits until both have replied: a verdict counts only for the content that the reviewer began with.
- **`code-reviewer`:** the step file, the branch, the output of `verify.ps1`, each decision taken during the step, and the agents' reports or result files behind each claim of a check ("applied by hand", "each", "all"), for its verdict. "Check the docs against the code, and each claim of a check against the reports: a claim that says more than they do is a finding. No builds and no test runs."
- **`tester`, job 1, the end-to-end run only,** if the step asks for one: the scenario rows, the label for `e2e-session.ps1` (the step's number) and the edge cases. "Change no file in the repository. Use the helpers of the skill `e2e-run`; say what they lack." The run starts the app, which builds, so `verify.ps1` must have ended.

Replace the Handover block with the verdict and the open findings. Then:
- **CHANGES REQUIRED, or a fault in the run:** a fix round (orchestrator.md, "Escalation"), then `verify.ps1` and the review again. Repeat the end-to-end run only for what the fix touches. MINOR findings are fixed in the same round, or listed in the Result note.
- **APPROVE:** `tester` makes the 3 to 5 hand mutations (not after a Stryker round, `finish-step`, item 2), each with the test project that should catch it, in one run of `scripts/dev/mutate.mjs`. That works on a copy, so both gates hold. Take the outcomes from its result file. A mutation that survives needs a test, which makes both gates stale.
- Open two to four screenshots yourself: the main result at 360 px dark and at 1280 px light, and what the run flags.

## 5. Close

1. Replace the Handover block with the Result note (`finish-step`, item 7), and set the step to `done` in the index table and in the first lines of its file. All of it is in `docs/plans/`, so the gates hold.
2. Look at `git status` for files that do not belong. Make one conventional commit, with the attribution trailer.
3. In a new command, push the branch. Fill in `.github/pull_request_template.md` as a file in the scratchpad and open the pull request with `gh pr create --body-file`; the body ends with the Claude Code line. The hook checks both gates; if it blocks, do what it says.
4. Wait for CI in the background (`gh run watch <id> --exit-status`).
   - The MongoDB container did not start, before any build: run the failed job again, once.
   - Anything else is a fault: find the cause, fix it, and pass both gates again before the next push.
5. Stop the agents that still run. Then report:
   - the pull request's address, what was built, open findings and what was not verified;
   - each fault that an agent met and fixed on the way, in one line: what it was, and whether it was in production code, in a test or in a script;
   - the title and the description for the merge commit, each in its own code block, ready to paste;
   - the run in two lines, from `node scripts/dev/workflow-report.mjs <branch>`.

## 6. The developer reviews and merges

- Changes that they ask for go through phases 2 to 5 again, on the same branch.
- When they say that it is merged: `git switch main`, `git pull`, `git fetch --prune`, delete the branch locally and on GitHub if it is still there, and check that CI passes on `main` with the full test count (`gh run view <id> --log | grep "total:"`).
- Do not begin the next step. The developer starts it, in a new session.
