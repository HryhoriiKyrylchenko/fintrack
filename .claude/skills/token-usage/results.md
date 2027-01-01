# Token usage per plan step

How much a plan step costs in Claude Code tokens, so a change to the guidance or the workflow can be measured. Measured with the skill `token-usage` (`SKILL.md` next to this file); its script reads the local transcripts only.

How to read the figures:
- **Cache writes are the largest part of the cost:** 46 %, cache reads 29 %, output 25 % (measured 20 to 31 Dec 2026). What enters a context is written once at a high price, and again when the cache has expired after a break; every turn then reads the whole context at a low one.
- The blocks below were recorded before costs were, and compare steps by their cache reads alone. Read their lessons with that in mind.
- The orchestrator ("main", Opus) costs the most: its context only grows during a session. The lever is a smaller main context, not fewer subagent calls.
- Compare steps of similar kind (Web with Web, back end with back end). Totals also depend on the amount of work.

## Costs of earlier steps

Worked out on 1 Jan 2027 with the script's prices of that day, while the transcripts of these sessions still existed: Claude Code deletes old ones, and the log lines of that time hold no cost. The shares are shares of the cost.

Stage 2, from step 17 on; earlier steps were not logged:

| Step | Sessions | Cost (USD) | Turns | Cache writes | Cache reads | Output | Uncached input |
|---|---|---|---|---|---|---|---|
| 17 | 2 | 18.68 | 366 | 31 % | 47 % | 23 % | 0 % |
| 18 | 2 | 19.12 | 358 | 31 % | 39 % | 29 % | 0 % |
| 19 | 1 | 6.62 | 201 | 34 % | 43 % | 23 % | 0 % |
| 20 | 1 | 8.76 | 253 | 37 % | 37 % | 26 % | 0 % |
| 21 | 2 | 10.64 | 134 | 51 % | 23 % | 26 % | 0 % |
| 22 | 1 | 14.70 | 215 | 52 % | 24 % | 25 % | 0 % |
| 23 | 1 | 10.22 | 122 | 51 % | 21 % | 28 % | 0 % |
| 24 | 2 | 16.79 | 247 | 42 % | 29 % | 30 % | 0 % |
| 25 | 2 | 12.68 | 166 | 52 % | 24 % | 25 % | 0 % |
| 26 | 1 | 11.31 | 165 | 45 % | 27 % | 28 % | 0 % |
| 27 | 1 | 11.44 | 145 | 47 % | 28 % | 26 % | 0 % |
| 28 | 1 | 13.77 | 131 | 43 % | 26 % | 30 % | 0 % |
| 29 | 2 | 13.44 | 147 | 50 % | 23 % | 27 % | 0 % |
| 30 | 1 | 12.13 | 124 | 45 % | 23 % | 32 % | 0 % |
| 31 | 1 | 5.80 | 100 | 43 % | 29 % | 28 % | 0 % |
| 31b | 1 | 20.12 | 223 | 53 % | 23 % | 24 % | 0 % |
| 32 | 1 | 12.91 | 364 | 32 % | 42 % | 26 % | 0 % |
| 32b | 2 | 12.61 | 145 | 51 % | 24 % | 25 % | 0 % |
| 32c | 1 | 21.11 | 259 | 55 % | 27 % | 18 % | 0 % |
| 32d | 2 | 12.60 | 199 | 57 % | 24 % | 20 % | 0 % |
| 33 | 4 | 27.51 | 502 | 50 % | 28 % | 23 % | 0 % |
| **total** | 32 | 292.95 | 4566 | 46 % | 29 % | 25 % | 0 % |

Stage 2c, steps 1 to 3 (without one session of step 2 that was never logged, 0.31 USD):

| Step | Sessions | Cost (USD) | Turns | Cache writes | Cache reads | Output | Uncached input |
|---|---|---|---|---|---|---|---|
| 1 | 2 | 4.98 | 50 | 57 % | 20 % | 23 % | 0 % |
| 2 | 12 | 7.46 | 84 | 61 % | 19 % | 20 % | 0 % |
| 3 | 1 | 6.72 | 96 | 52 % | 24 % | 24 % | 0 % |

## Baseline (k = thousand tokens)

| Step | Agent | Model | Turns | Context at start | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|---|---|
| 11 (Web, M), before the guidance split | main | Opus | 120 | 57.0k | 129.6k | 313.3k | 25,551k | 79.6k |
| | frontend-implementer | Sonnet | 56 | 18.9k | - | 212.9k | 7,915k | 92.3k |
| | code-reviewer (review) | Opus | 28 | 19.0k | - | 138.8k | 2,462k | 23.2k |
| | code-reviewer (re-review) | Opus | 12 | 18.5k | - | 98.1k | 657k | 13.6k |
| | **total** | | 216 | | | | 36,584k | 208.6k |
| 13 (Web, R), after the split (PR #92, #93) | main | Opus | 169 | 52.9k | 138.5k | 346.5k | 41,552k | 80.8k |
| | frontend-implementer | Sonnet | 43 | 19.2k | - | 170.7k | 4,660k | 61.3k |
| | code-reviewer (review) | Opus | 19 | 19.5k | - | 112.9k | 1,504k | 17.5k |
| | code-reviewer (flaky model test fix, extra work) | Opus | 18 | 18.3k | - | 81.1k | 860k | 13.0k |
| | **total** | | 249 | | | | 48,576k | 172.6k |

Findings (13 Dec 2026):
- The split of the plan worked where it was aimed: the implementer's cache reads fell by 41 % and its peak context by 20 %; the first review's cache reads fell by 39 %.
- The orchestrator grew: 169 turns at a context of up to 346k, never compacted. It read code and the notes of earlier steps before delegating (139k at the first delegation), read some files twice (a 26 KB page, the e2e script, two git diffs of about 20k characters), and kept e2e logs and 21 screenshots in its context.
- Rules added to the skill `run-plan-step` as a result: a handover with a fresh session or `/compact` after the implementation, no broad code reading by the orchestrator, no repeated reads, and the e2e run and the mutations in a Sonnet subagent.

## Later steps

One block per step up to stage 2c step 3. From step 4 on the `SessionEnd` hook logs each session's cost, and a stage gets one table at its end (`SKILL.md`).

### Step 15 (R, docs), session `aeaa8398`

The session also held the design discussion that led to C21 to C27.

| Agent | Model | Turns | Peak context | Cache reads | Output |
|---|---|---|---|---|---|
| main | Opus | 74 | 198.9k | 10.0M | 52.3k |
| planner | Opus | 35 | 221.2k | 4.7M | 98.0k |
| general-purpose spec edits (two rounds) | Opus | 71 | 210.1k | 9.8M | 51.8k |
| code-reviewer (two rounds) | Opus | 38 | 171.1k | 4.2M | 31.2k |
| **total** | | | | 28.8M | 233.3k |

Lesson: delegating the large ARCHITECTURE edits kept main's context under 200k. The spec agent was the largest single cost, because it read ARCHITECTURE's long lines whole. Next time, brief it with exact line anchors.

### Step 16 (back end, C), session `638a3371`

The first step run with the `run-plan-step` rules of 13 Dec (no broad reading by the orchestrator, verification in a Sonnet subagent). No end-to-end run (the Api was not wired until step 17).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 57 | 101.5k | 155.7k | 6.4M | 33.2k |
| ledger (implementation) | Opus | 184 | - | 366.2k | 36.2M | 205.6k |
| test-writer (hand mutations) | Sonnet | 12 | - | 32.9k | 0.3M | 6.7k |
| code-reviewer | Opus | 41 | - | 187.0k | 4.7M | 23.7k |
| **total** | | 294 | | | 47.6M | 269.2k |

Lesson: the orchestrator rules worked: main delegated at 101.5k (step 13: 138.5k) and took 14 % of the cache reads (step 13: 86 %). The cost moved to the implementer: `ledger` on Opus ran 184 turns up to 366k without compacting, 76 % of the step. The next lever is the implementer's context: from step 17, a C step is briefed in two slices, each a fresh agent call (skill `run-plan-step`, section 2).

### Step 17 (back end, C, with Api and docs), sessions `bf3a2076` and `69b610d0`

The first C step briefed in two slices, each a fresh `ledger` call. The step was handed over to a fresh session after the implementation: `bf3a2076` ran the slices, `69b610d0` the verification, review and fixes. The end-to-end run was part of the Sonnet verification. Not counted: the earlier session `738e30a6` (main only, 127 turns, 23.6M cache reads), which recorded step 16's usage, changed the skills and wrote the slice briefs.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (implementation session) | Opus | 22 | 83.3k | 115.9k | 2.0M | 13.1k |
| main (review session) | Opus | 47 | 76.9k | 129.5k | 4.9M | 24.5k |
| ledger (slice 1: Budget pure layers) | Opus | 101 | - | 278.7k | 17.3M | 66.4k |
| ledger (slice 2: edges, Api, docs) | Opus | 84 | - | 250.7k | 13.2M | 62.3k |
| test-writer (verification run) | Sonnet | 41 | - | 89.4k | 2.6M | 23.8k |
| code-reviewer (review) | Opus | 41 | - | 159.7k | 4.1M | 22.9k |
| ledger (review fixes) | Sonnet | 24 | - | 56.9k | 1.0M | 12.8k |
| code-reviewer (re-review) | Opus | 6 | - | 47.1k | 0.2M | 3.3k |
| **total** | | 366 | | | 45.3M | 229.0k |

Lesson: the two slices lowered the implementer's peak from 366k (step 16) to 279k and 251k, but not its cost: together they read 30.5M (step 16: 36.2M), still 67 % of the step, for a larger change. The handover kept both mains under 130k (step 16: 156k). Review fixes on Sonnet were cheap (1.0M). The preparation session cost about half the step on its own; preparing briefs in the step's own session, or in a delegated planner call, would save most of it.

### Step 18 (tool, C: migration, scripts, docs), session `9a1fd0d9`

One session with a `/compact` at the handover instead of a second session; the developer's own run was a separate, later action. The `ledger` fix call was resumed once with `SendMessage` for the review's MINORs, so its row holds both rounds.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 105 | 80.6k | 176.9k | 13.4M | 62.5k |
| ledger (slice 1: migration core) | Opus | 70 | - | 233.5k | 10.8M | 96.1k |
| ledger (slice 2: backup marker, fingerprint) | Opus | 43 | - | 144.0k | 4.2M | 50.6k |
| test-writer (verification run) | Sonnet | 63 | - | 115.5k | 4.7M | 32.4k |
| ledger (M1 test, then review fixes) | Opus | 38 | - | 116.2k | 2.8M | 27.7k |
| code-reviewer (review) | Opus | 25 | - | 139.6k | 2.4M | 20.9k |
| **total** | | 344 | | | 38.3M | 290.2k |

Lesson: compared with step 17 (C, two slices), the slices read half as much (15.0M against 30.5M, 39 % of the step) and peaked lower (234k and 144k against 279k and 251k), since slice 2 only added the edges. The orchestrator grew instead: 13.4M (35 %), from staying in one session across the compact, the waits on agents and CI, the PR flow and the developer's run script. Briefing the fix rounds on Opus cost little (2.8M), and one review round sufficed.

### Step 19 (Web, M), session `e7cc9060`

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 84 | 77.0k | 164.0k | 10.1M | 33.4k |
| frontend-implementer (implementation) | Sonnet | 45 | - | 134.6k | 4.6M | 35.9k |
| test-writer (verification run) | Sonnet | 47 | - | 74.6k | 2.4M | 21.1k |
| test-writer (re-shoot history dialog, 360 px) | Sonnet | 12 | - | 40.0k | 0.4M | 6.7k |
| code-reviewer (review) | Opus | 13 | - | 74.7k | 0.6M | 9.4k |
| **total** | | 201 | | | 18.0M | 106.4k |

Lesson: half the cost of step 11, the baseline Web M step (18.0M against 36.6M; main 10.1M against 25.6M, peak 164k against 313k), but the orchestrator was 56 % of it (10.1M), more than every subagent together: with Sonnet doing the work, the main session's reading and checking is now the cost to cut. The review was cheap (0.6M) for a Web-only diff.

### Step 20 (back end, M, both ledgers), session `7ce6dcdf`

Two slices split by context (Accounts, then Budget), each a fresh `ledger` call on Sonnet; the review's fixes in a third.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 71 | 86.7k | 128.2k | 7.0M | 32.9k |
| ledger (slice 2: Budget home accounts) | Sonnet | 59 | - | 179.7k | 6.7M | 48.7k |
| ledger (slice 1: Accounts purpose) | Sonnet | 40 | - | 175.5k | 4.7M | 41.9k |
| ledger (review fixes) | Sonnet | 11 | - | 51.2k | 0.4M | 6.3k |
| code-reviewer (review) | Opus | 26 | - | 109.8k | 2.0M | 18.4k |
| test-writer (verification run) | Sonnet | 46 | - | 84.8k | 2.5M | 25.1k |
| **total** | | 253 | | | 23.3M | 173.3k |

Lesson: two write paths in two contexts cost 23.3M, more than the Web M step 19 (18.0M) and about half of step 17 (C, 45.3M). The main session took 7.0M (30 %; step 19: 10.1M, 56 %) with a lower peak (128k against 164k), and a fresh call for the review fixes was cheap (0.4M).

### Step 21 (back end, C, read-only query), session `50cdfb23`

Two slices (the pure split, then the handler, DTOs and docs), each a fresh `implementer` call on Sonnet.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 61 | 127.6k | 183.0k | 8.5M | 50.8k |
| implementer (slice 1: ReconciliationParts) | Sonnet | 8 | - | 89.0k | 0.4M | 25.9k |
| implementer (slice 2: handler, DTOs, docs) | Sonnet | 21 | - | 185.2k | 2.6M | 63.7k |
| code-reviewer (review) | Opus | 9 | - | 169.8k | 0.7M | 17.8k |
| test-writer (verification run) | Sonnet | 29 | - | 130.1k | 2.7M | 38.0k |
| **total** | | 128 | | | 14.9M | 196.2k |

Lesson: the cheapest recorded step from 17 on (14.9M against step 20's 23.3M), although a C step: a read-only query with a pure first slice took few turns. The main session was 57 % of it (8.5M; step 20: 30 %), and it already held 127.6k before the first delegation (step 20: 86.7k), so the reading before the brief is the cost to cut.

### Step 22 (Web, C, with a small contract slice), session `960198f9`

Three slices (the `Rest` contract, then home accounts and purpose, then reconciling by groups), each a fresh call on Sonnet. The session also made the bottom navigation fix (PR #113).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 73 | 122.5k | 172.4k | 8.7M | 47.9k |
| implementer (slice 1: Rest contract) | Sonnet | 12 | - | 104.7k | 0.8M | 17.4k |
| frontend-implementer (slice A: home accounts, purpose) | Sonnet | 10 | - | 135.7k | 0.8M | 27.7k |
| frontend-implementer (slice B: reconcile by groups) | Sonnet | 11 | - | 173.8k | 1.2M | 42.4k |
| test-writer (verification run) | Sonnet | 51 | - | 254.0k | 8.5M | 71.0k |
| test-writer (hand mutations and recheck) | Sonnet | 36 | - | 129.7k | 3.5M | 31.1k |
| code-reviewer (review) | Opus | 9 | - | 215.2k | 0.8M | 22.7k |
| frontend-implementer (review fixes) | Sonnet | 10 | - | 158.1k | 1.1M | 24.6k |
| code-reviewer (bottom navigation fix) | Opus | 3 | - | 39.3k | 0.1M | 3.2k |
| **total** | | 215 | | | 25.4M | 287.8k |

Lesson: a C Web step cost more than the M Web step 19 (25.4M against 18.0M), but not through the code: the three slices took 2.8M together, while the two `test-writer` runs took 12.0M (47 %), as much as step 19's main session and review together. The main session was 34 % (8.7M; step 19: 56 %). The browser run with many edge cases is now the cost to cut.

### Step 23 (back end, C, read-only queries), session `c0bb6155`

Two slices (the handlers, then functions, pins and docs), each a fresh `implementer` call on Sonnet.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 47 | 136.3k | 188.1k | 6.4M | 49.5k |
| implementer (slice 1: report handlers) | Sonnet | 18 | - | 236.2k | 2.6M | 77.8k |
| implementer (slice 2: functions, pins, docs) | Sonnet | 18 | - | 147.2k | 1.8M | 29.1k |
| test-writer (verification run) | Sonnet | 26 | - | 151.3k | 2.6M | 35.5k |
| code-reviewer (review) | Opus | 7 | - | 185.8k | 0.6M | 16.9k |
| code-reviewer (follow-up fixes) | Opus | 6 | - | 117.5k | 0.4M | 5.7k |
| **total** | | 122 | | | 14.5M | 214.5k |

Lesson: about the same as step 21, the other read-only C step (14.9M), though it added four queries and a second review. The main session was 44 % (6.4M; step 21: 57 %), but it again held over 125k before the first delegation (136.3k), so the reading before the brief is still the cost to cut.

### Step 24 (Web, C), session `2cccbe09`

A spike on the MudBlazor charts, then two slices (colours and net worth; the other three tabs and the marker), each a fresh `frontend-implementer` call on Sonnet. The session also made the rates test fix (PR #116).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 76 | 107.4k | 268.7k | 12.6M | 64.3k |
| frontend-implementer (spike: MudBlazor charts) | Sonnet | 28 | - | 140.0k | 2.6M | 34.2k |
| frontend-implementer (slice A: colours, net worth) | Sonnet | 14 | - | 170.4k | 1.4M | 53.7k |
| frontend-implementer (slice B: three tabs, marker) | Sonnet | 25 | - | 244.9k | 4.2M | 103.0k |
| test-writer (verification run) | Sonnet | 55 | - | 253.2k | 9.1M | 71.1k |
| test-writer (recheck of the fixes) | Sonnet | 30 | - | 140.5k | 2.9M | 39.2k |
| code-reviewer (review) | Opus | 10 | - | 201.4k | 1.0M | 25.2k |
| code-reviewer (rates test fix) | Opus | 4 | - | 62.8k | 0.1M | 3.7k |
| **total** | | 242 | | | 33.9M | 394.4k |

Lesson: more than the other C Web step, 22 (33.9M against 25.4M). The two `test-writer` runs cost the same as there (12.0M, 35 %); the growth is in the main session (12.6M, 37 %; step 22: 8.7M), which peaked at 268.7k, and in the spike and slices (8.2M; step 22: 2.8M).

### Step 25 (back end, M), session `9bbba970`

Two slices (Domain and Application, then storage, function and docs), each a fresh `ledger` call on Sonnet. The session also made the waiver fix (PR #118).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 64 | 127.6k | 184.3k | 8.5M | 48.1k |
| ledger (slice 1: Domain and Application) | Sonnet | 23 | - | 211.5k | 3.4M | 66.7k |
| ledger (slice 2: storage, function, docs) | Sonnet | 15 | - | 130.5k | 1.4M | 23.5k |
| test-writer (verification run) | Sonnet | 19 | - | 101.8k | 1.4M | 23.1k |
| code-reviewer (review) | Opus | 5 | - | 178.9k | 0.4M | 10.1k |
| ledger (waiver fix) | Sonnet | 22 | - | 204.2k | 3.2M | 41.7k |
| code-reviewer (waiver fix) | Opus | 6 | - | 188.2k | 0.5M | 12.6k |
| **total** | | 154 | | | 18.7M | 225.7k |

Lesson: cheaper than the other M back-end step, 20 (18.7M against 23.3M), although it includes the waiver fix (3.7M for its two agents). The two slices took 4.8M (step 20: 11.4M) in far fewer turns. The main session was 45 % (8.5M; step 20: 30 %) and held 127.6k before the first delegation, so the reading before the brief is again the cost to cut.

### Step 26 (Web, M), session `6648c298`

One `frontend-implementer` call on Sonnet. The session also made the dialog closing fix (PR #121) and the goal hint fix (PR #122).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 71 | 119.4k | 224.6k | 11.0M | 62.3k |
| frontend-implementer (goals) | Sonnet | 14 | - | 155.8k | 1.4M | 57.0k |
| code-reviewer (review) | Opus | 6 | - | 114.3k | 0.4M | 12.6k |
| code-reviewer (second review) | Opus | 4 | - | 81.9k | 0.1M | 9.6k |
| test-writer (verification run) | Sonnet | 48 | - | 182.7k | 5.2M | 44.0k |
| frontend-implementer (review fixes) | Sonnet | 11 | - | 93.4k | 0.7M | 22.1k |
| code-reviewer (goal hint fix) | Opus | 6 | - | 44.8k | 0.2M | 4.0k |
| code-reviewer (dialog closing fix) | Opus | 5 | - | 91.5k | 0.2M | 8.6k |
| **total** | | 165 | | | 19.2M | 220.2k |

Lesson: about the same as the other M Web step, 19 (19.2M against 18.0M), although it includes two follow-up fixes. The main session was 57 % (11.0M; step 19: 56 %) and held 119.4k before the first delegation; the verification run was 27 % (5.2M).

### Step 27 (back end, M), session `843fcffb`

One `ledger` call on Sonnet. The session also made the two model coverage fixes (PRs #124 and #125).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 72 | 109.1k | 192.1k | 10.8M | 70.5k |
| ledger (priority, remainder policy) | Sonnet | 32 | - | 254.6k | 5.9M | 70.3k |
| test-writer (verification run) | Sonnet | 24 | - | 125.7k | 1.9M | 27.7k |
| code-reviewer (review) | Opus | 7 | - | 148.4k | 0.6M | 11.8k |
| code-reviewer (Budget coverage fix) | Opus | 5 | - | 142.0k | 0.3M | 10.4k |
| code-reviewer (Accounts coverage fix) | Opus | 5 | - | 70.9k | 0.2M | 4.8k |
| **total** | | 145 | | | 19.6M | 195.4k |

Lesson: about the same as the other M back-end step, 25 (19.6M against 18.7M), with two follow-up fixes included. One `ledger` call for the whole step took 5.9M and peaked at 254.6k, more than step 25's two slices together (4.8M). The main session was 55 % (10.8M; step 25: 45 %).

### Step 28 (back end, C), session `6f9d8ee0`

Two `ledger` slices: the first on Opus (planner and handler), the second on Sonnet (edges and docs).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 56 | 130.9k | 244.4k | 9.7M | 68.5k |
| ledger (slice 1: planner, handler) | Opus | 28 | - | 310.7k | 5.9M | 95.0k |
| ledger (slice 2: edges and docs) | Sonnet | 19 | - | 179.4k | 2.0M | 34.7k |
| code-reviewer (review) | Opus | 5 | - | 182.8k | 0.3M | 14.3k |
| test-writer (verification run) | Sonnet | 23 | - | 130.2k | 2.1M | 29.3k |
| **total** | | 131 | | | 20.2M | 241.8k |

Lesson: a C step at the cost of an M back-end step (step 27: 19.6M). One review and no fix round by an agent kept it there. The main session was 48 % (9.7M; step 27: 55 %) and held 130.9k before the first delegation; slice 1 was 29 % (5.9M) and peaked at 310.7k.

### Step 29 (Web, C), sessions `671e5c6c`, `08991e3a` and `3436e1ba`

Two `frontend-implementer` slices on Sonnet, then a new session for the verification run and the review. The third session made the browser check of the two cases left open (PR #128).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (slices) | Opus | 18 | 159.1k | 207.1k | 2.6M | 19.9k |
| frontend-implementer (slice 1: Web logic) | Sonnet | 23 | - | 261.3k | 3.8M | 102.0k |
| frontend-implementer (slice 2: screens and docs) | Sonnet | 18 | - | 183.3k | 2.2M | 48.4k |
| main (verification, review, close) | Opus | 32 | 97.0k | 171.5k | 4.4M | 22.3k |
| test-writer (verification run) | Sonnet | 42 | - | 310.6k | 8.0M | 71.7k |
| code-reviewer (review) | Opus | 8 | - | 215.7k | 0.9M | 21.0k |
| code-reviewer (second review) | Opus | 6 | - | 109.0k | 0.4M | 6.6k |
| main (browser check) | Opus | 14 | 97.6k | 115.6k | 1.4M | 9.3k |
| test-writer (browser check) | Sonnet | 12 | - | 124.8k | 0.8M | 19.0k |
| **total** | | 173 | | | 24.5M | 320.2k |

Lesson: the handover to a new session kept the main sessions at 34 % (8.4M; step 28: 48 %), though the step is larger. The verification run became the largest single part (8.0M, 33 %) and peaked at 310.6k.

### Step 30 (back end, M), session `8c2d59a0`

One `senior-implementer` call on Opus for the step, and a second one for a follow-up: the page reads in parallel.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 45 | 130.5k | 181.4k | 6.1M | 41.9k |
| senior-implementer (journal paging, types filter) | Opus | 20 | - | 312.7k | 4.1M | 89.2k |
| senior-implementer (page reads in parallel) | Opus | 9 | - | 104.8k | 0.6M | 20.2k |
| test-writer (verification run) | Sonnet | 45 | - | 181.8k | 5.8M | 46.4k |
| code-reviewer (review) | Opus | 5 | - | 156.7k | 0.3M | 17.4k |
| **total** | | 124 | | | 16.9M | 215.1k |

Lesson: the cheapest M back-end step since step 25 (16.9M; step 27: 19.6M, step 25: 18.7M). The main session was 36 % (6.1M; step 27: 55 %) with 45 turns. The verification run cost almost as much as the main session (5.8M, 34 %).

### Step 31 (Web, M, with a small contract slice), session `a52d6a15`

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 34 | 125.4k | 180.2k | 4.8M | 27.3k |
| test-writer (verification run and mutations) | Sonnet | 40 | - | 165.1k | 4.2M | 47.9k |
| frontend-implementer (journal switch and plan label) | Sonnet | 19 | - | 148.5k | 1.9M | 38.7k |
| code-reviewer (review) | Opus | 7 | - | 106.8k | 0.4M | 11.4k |
| **total** | | 100 | | | 11.4M | 125.2k |

Lesson: the cheapest of the last four steps (11.4M; step 30: 16.9M). The main session was 42 % (4.8M; step 30: 36 %), and the verification run 37 % (4.2M), more than twice the implementation (1.9M).

### Step 31b (back end and Web, C), session `c8cb4429`

Three slices (FX, kernel currencies, Web), then the workflow pilot's fixes to `verify.ps1` on the same branch. Session `8ee85da2` (the W2 gates) is left out.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 84 | 75.4k | 216.5k | 10.3M | 51.1k |
| backend-implementer (slice 2: kernel currencies) | Opus | 20 | - | 241.8k | 3.5M | 59.8k |
| backend-implementer (slice 1: FX) | Opus | 10 | - | 174.2k | 1.0M | 50.7k |
| frontend-implementer (slice 3: Web) | Sonnet | 22 | - | 205.7k | 3.1M | 30.6k |
| test-writer (hand mutations) | Sonnet | 6 | - | 50.4k | 0.2M | 4.8k |
| test-writer (end-to-end run) | Sonnet | 52 | - | 277.8k | 8.6M | 56.5k |
| code-reviewer (review) | Opus | 11 | - | 217.4k | 1.2M | 17.6k |
| backend-implementer (verify.ps1 and workflow log fixes) | Sonnet | 10 | - | 97.0k | 0.6M | 16.1k |
| code-reviewer (review of the workflow fixes) | Opus | 8 | - | 110.3k | 0.6M | 11.4k |
| **total** | | 223 | | | 29.2M | 298.5k |

Lesson: more than the other back-end C step, 28 (29.2M against 20.2M), though the first pilot of `step-context.mjs` cut the context at the first delegation to 75.4k (step 28: 130.9k). The end-to-end run was the largest part (8.6M, 29 %), and the three slices together 7.6M (26 %); the main session was 35 % (10.3M; step 28: 48 %).

### Step 32 (tests, M), session `ae0a1d30`

Stryker runs by the orchestrator, survivors in five `test-writer` calls by project. Session `2aa1f294` (the workflow fixes P7 to P14) is left out.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 111 | 68.5k | 212.7k | 15.4M | 65.1k |
| code-reviewer (review) | Opus | 36 | - | 149.7k | 3.7M | 20.6k |
| test-writer (survivors: Budget.Domain) | Sonnet | 23 | - | 69.5k | 1.2M | 16.5k |
| test-writer (survivors: Infrastructure) | Sonnet | 47 | - | 132.8k | 4.5M | 32.7k |
| test-writer (ReplaySpeedTests) | Sonnet | 37 | - | 147.8k | 4.0M | 34.6k |
| backend-implementer (weekly Stryker matrix) | Sonnet | 5 | - | 28.9k | 0.1M | 2.7k |
| test-writer (hand mutations) | Sonnet | 13 | - | 38.9k | 0.4M | 4.5k |
| test-writer (survivors: Kernel and Budget) | Sonnet | 16 | - | 76.8k | 0.8M | 12.9k |
| test-writer (survivors: Kernel, Accounts) | Sonnet | 32 | - | 98.4k | 2.1M | 25.3k |
| test-writer (survivors: Budget.Application) | Sonnet | 39 | - | 107.6k | 3.1M | 28.9k |
| test-writer (two Sonar findings) | Sonnet | 5 | - | 31.2k | 0.1M | 2.2k |
| **total** | | 364 | | | 35.3M | 246.0k |

Lesson: no earlier step of this kind to compare with; it cost more than the C step 31b (35.3M against 29.2M). The agents stayed small (peaks under 150k), but the main session ran the Stryker rounds itself: 111 turns, 44 % (15.4M; step 31b: 35 %).

### Step 32b (tests, scripts and CI, C), sessions `54131590` and `db84eade`

Two slices in the first session, then a handover; review, fixes and mutations in the second. Left out: `258a88db` (it planned the step and fixed the hooks) and `8ee85da2` (the W2 gates).

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (first session) | Opus | 34 | 82.3k | 160.2k | 4.2M | 22.9k |
| backend-implementer (slice 2: script, test, CI) | Opus | 28 | - | 174.8k | 3.6M | 30.4k |
| backend-implementer (slice 1: proofs, harness) | Opus | 23 | - | 170.5k | 2.6M | 60.3k |
| main (second session) | Opus | 37 | 60.7k | 124.5k | 3.7M | 16.8k |
| backend-implementer (two review findings) | Sonnet | 7 | - | 47.1k | 0.2M | 3.8k |
| test-writer (hand mutations) | Sonnet | 5 | - | 52.2k | 0.2M | 5.2k |
| code-reviewer (review) | Opus | 11 | - | 168.3k | 0.9M | 22.6k |
| **total** | | 145 | | | 15.3M | 162.1k |

Lesson: about half of the other multi-slice C step, 31b (15.3M against 29.2M). It had no separate end-to-end run (8.6M in 31b), and the handover kept the main session at 7.9M over two sessions (31b: 10.3M in one).

### Step 32c (tests, C, with markup in the Web app), session `037cc577`

The UI check of MudBlazor 9.17.0 (PR #146) was made in the same session.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 91 | 77.8k | 248.5k | 16.0M | 50.3k |
| test-writer (rows 1 to 11) | Sonnet | 28 | - | 288.5k | 5.2M | 78.5k |
| test-writer (rows 12 to 21, closing, offline) | Sonnet | 44 | - | 323.9k | 10.2M | 77.5k |
| frontend-implementer (landmark and named cards) | Sonnet | 13 | - | 77.0k | 0.6M | 18.4k |
| test-writer (new names, final runs) | Sonnet | 48 | - | 148.0k | 4.1M | 38.0k |
| test-writer (UI check of MudBlazor 9.17.0) | Sonnet | 19 | - | 89.9k | 1.0M | 14.3k |
| code-reviewer (review) | Opus | 16 | - | 227.9k | 2.0M | 24.7k |
| **total** | | 259 | | | 39.0M | 301.6k |

Lesson: 2.5 times the other C step of the suite, 32b (39.0M against 15.3M). The main session went on in one session up to a context of 248.5k and took 41 % (16.0M; step 32b: 7.9M over two sessions with a handover), and the second scenario slice was the largest agent (10.2M, peak 323.9k).

### Step 32d (tests, M), sessions `cadb2b95` and `84859ce6`

The tests in the first session, then a handover; review, fixes and mutations in the second.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (first session) | Opus | 22 | 120.5k | 180.2k | 2.7M | 25.0k |
| test-writer (tests 1 to 6) | Sonnet | 33 | - | 180.6k | 4.5M | 39.6k |
| test-writer (tests 7 to 11) | Sonnet | 42 | - | 205.4k | 6.1M | 47.6k |
| main (second session) | Opus | 43 | 65.4k | 117.9k | 3.9M | 20.2k |
| test-writer (review findings) | Sonnet | 14 | - | 81.0k | 0.7M | 10.5k |
| code-reviewer (review) | Opus | 12 | - | 237.3k | 1.5M | 20.0k |
| test-writer (hand mutations) | Sonnet | 33 | - | 85.2k | 1.9M | 20.5k |
| **total** | | 199 | | | 21.5M | 183.5k |

Lesson: about half of the suite's scenario step, 32c (21.5M against 39.0M). The handover kept the main session at 6.6M over two sessions (32c: 16.0M in one); the two slices that wrote the tests were half of the total (10.6M).

### Stage 2c step 1 (R, docs), sessions `f6b60fe0` and `76484282`

The documents in the first session, then review and close in the second.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (first session) | Opus | 16 | - | 203.4k | 2.3M | 32.0k |
| main (second session) | Opus | 23 | 55.1k | 77.8k | 1.5M | 9.0k |
| code-reviewer (review) | Opus | 11 | - | 178.3k | 1.3M | 16.6k |
| **total** | | 50 | | | 5.1M | 57.6k |

Lesson: less than a fifth of the other docs step that recorded decisions, stage 2 step 15 (5.1M against 28.8M). The orchestrator wrote the documents itself in 16 turns, and the design discussion and the planner were not in these sessions.

### Stage 2c step 2 (guidance files and scripts), sessions `b6ccd9df` and `97596ff8`

The changes in the first session, then review and close in the second.

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main (first session) | Opus | 20 | 140.7k | 217.6k | 2.9M | 29.4k |
| backend-implementer (scripts and self-tests) | Sonnet | 19 | - | 132.4k | 1.8M | 36.2k |
| main (second session) | Opus | 24 | 48.8k | 99.8k | 1.9M | 11.5k |
| code-reviewer (review) | Opus | 11 | - | 190.2k | 1.2M | 15.4k |
| **total** | | 74 | | | 7.8M | 92.5k |

Lesson: half as much again as the docs step before it, stage 2c step 1 (7.8M against 5.1M); the difference is mostly the one implementer (1.8M). The orchestrator wrote the guidance files itself and reached 217.6k before the handover.

### Stage 2c step 3 (scripts and self-tests, M), session `42ad52ac`

| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |
|---|---|---|---|---|---|---|
| main | Opus | 38 | 78.8k | 134.5k | 3.8M | 24.3k |
| backend-implementer (verify.ps1 and self-test) | Sonnet | 45 | - | 213.8k | 6.2M | 71.1k |
| code-reviewer (review) | Opus | 13 | - | 168.3k | 1.2M | 20.8k |
| **total** | | 96 | | | 11.2M | 116.2k |

Lesson: 1.4 times the other scripts step, stage 2c step 2 (11.2M against 7.8M). The implementer wrote the scripts here and took 55 % of it (6.2M; step 2: 1.8M); the main session stayed in one session and took less than in step 2 (3.8M against 4.8M over two).
