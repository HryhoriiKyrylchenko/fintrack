# Step 1. Record the decisions of stage 2c (R)

Status: done. Branch: `stage-2c/01-record-decisions`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: all of [decisions.md](decisions.md); mainly [E2](decisions.md#e2), [E3](decisions.md#e3) and [E26](decisions.md#e26).

- **Agent:** orchestrator
- **Depends on:** the developer's approval of the plan
- **Goal:** the approved decisions stand in the specification before any code. No code.

**How to start it:** until this step is merged, `CLAUDE.md` still names the plan index of stage 2, so `node scripts/dev/step-context.mjs 1` would print step 1 of stage 2. Use `node scripts/dev/step-context.mjs 1 --stage 2c`.

## What we do

1. `CLAUDE.md`: "Current phase" names stage 2c, and the words "Plan index:" are followed by the path of the stage 2c index in backticks (`step-context.mjs` reads the stage from the first such place). Rule 5 and rule 9 stay; they gain "none is pending" for the one-time migration in step 10b, not here. "Each bucket has its own currency" gets "(until plan 2c step 24)". Rule 6 gets: "(planned in plan 2c, E11: how a plan's month is judged in a bucket with a limit and several currencies also takes published rates, as a parameter; no amount of money does)".
2. `docs/ARCHITECTURE.md`: record as **planned in plan 2c**, beside the text that is still true, so that no section describes code that does not exist:
   - 2.2, 2.6: the exception of E2, with its end; 2.3: the shared write path (E19);
   - 3, 4.1 to 4.9: places, entry fields, several currencies, the rates of a limit, reversals, reconciliation (E4 to E16);
   - 7: invariants 1, 2, 6, 8, 10 and 14 as they will be;
   - 2.3, 3, 4.5, 4.6, 7 and 13.4 for E11: what a plan's finished month asked for in a bucket with a limit and several currencies is judged by the official rate of its last day; amounts come from the journal alone;
   - 8: this stage's row, with a link to the index; phases 3 to 5, the stage between 5 and 6, and "Later" as in E26;
   - 5.5 and 13: the reports and hints that moved (E26);
   - 14.2 and 14.4: the account on every entry is done here and not in phase 5a.
3. `docs/DECISIONS.md`: one row per decision E1 to E27 that changes the spec or an earlier decision. Name what it replaces: C3 and C25 (E5), C24 (E15), part of C21 (E5), C23's tool (E3), "Entries are added on one page with a summary step" (E20), and for E11 the rows on B8 (invariant 6), B12 (limits) and C6 (reports), which it refines.
4. `docs/DESIGN.md` 8 and 9: the rule for forms and messages (E20); the bucket card and the first setup (E18), as planned.
5. `docs/plans/before-phase-3.md`: one line at the top that says it is planned here, and where; one line at the point about the two large pages: changed on 1 Jan 2027, they are split in step 16 (E18).
6. The merge note of stage 2 step 33 (PR #152) in its step file; `step-context.mjs` does not print it, because that step belongs to another index.

## Done when

- `node scripts/dev/step-context.mjs 2` prints step 2 of stage 2c without `--stage`.
- `node scripts/dev/guidance-check.mjs` is clean.
- `git diff --stat main` lists only `CLAUDE.md` and files in `docs/`.
- Every row of the table "Contradictions found" in decisions.md has its place in ARCHITECTURE.

## Result

**Result (1 Jan 2027):** the decisions of stage 2c stand in the specification, beside the text that is still true. No code.

- **Built:** `CLAUDE.md` (current phase, plan index, rule 6, the currency line); `docs/ARCHITECTURE.md` ("Planned in plan 2c" paragraphs in 2.2, 2.3, 2.6, 3, 4.1 to 4.9, 7, 13.1, 13.4, 14, 14.1, 14.2 and 14.4; changed in place: 5.5, 8, 13.2, 13.3); `docs/DECISIONS.md` (24 rows: E1 to E20 and E23 to E26); `docs/DESIGN.md` 8 and 9; `docs/plans/before-phase-3.md`; the merge note of stage 2 step 33.
- **Settled during the step** (each checked by `code-reviewer`):
  1. Roadmap text (5.5, 8, 13.2, 13.3) is changed in place, because it describes no code; everything else is added beside the text that is still true. A yearly summary, which E26 does not name, stays in 13.3 without a phase.
  2. E8 has a decision row and a place in ARCHITECTURE 3, though the plan does not mark it "changes the spec": its rate of a day is what E11 builds on. E1, E23, E24 and E25 have rows because they change earlier rows. E21, E22, E27 and E28 have none; E12's row covers the open item of E27 about a missing rate.
  3. Earlier rows of the log are not edited; each new row names what it replaces or refines.
  4. ARCHITECTURE 14.4 says that an own-account transfer that moves a bucket's money is a `Move`. That is read from E5, not written there in these words. Section 8 (phase 5a) says the same.
  5. ARCHITECTURE 2.7 ("CI") still says that the browser suite runs weekly: step 5 changes it.
  6. Step 33 of stage 2 has no token block: this step asks for its merge note only.
- **Found in review:** APPROVE in two rounds. The first had three MINOR findings in ARCHITECTURE, all fixed: section 8 still gave phase 5a every own-account transfer; invariant 11 was missing from the planned invariants of section 7; 2.6 and 14.2 said "has money there" where E6 says "a non-zero place". The second had none.
- **Verified:** `verify.ps1` passed on content `ec1a160012b7`, hygiene and guidance only. Builds, tests and Sonar were left out because no code differs from `main`. `step-context.mjs 2` prints step 2 of stage 2c without `--stage`, and every row of "Contradictions found" has its place.
- **Not verified:** builds and tests locally (CI runs them); no end-to-end run and no mutations, because there is no code.
- *Merged as PR #155 (`e737a4f`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped).*
