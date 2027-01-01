# Step 1. Record the decisions of stage 2c (R)

Status: todo. Branch: `stage-2c/01-record-decisions`. Plan: [stage 2c](../stage-2c-plan.md).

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
