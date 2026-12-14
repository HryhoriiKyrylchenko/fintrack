# Step 15. Record the Accounts decisions (R)

Phase 2, Accounts context (before stage 2b). Status: done. Branch: `stage-2/15-record-accounts-decisions`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C21](decisions.md#c21), [C22](decisions.md#c22), [C23](decisions.md#c23), [C24](decisions.md#c24), [C25](decisions.md#c25), [C26](decisions.md#c26), [C27](decisions.md#c27).
- **Goal:** the spec, rules and design guide describe two linked ledgers before any code moves. No code changes in this step.
- **What we do:**
  - Commit the revised plan as approved, with C26 as decided by the developer.
  - ARCHITECTURE:
    - 2.1: the context list gains `Accounts`.
    - 2.2: `budget_accounts` gives way to the `accounts_*` collections; the guard role `Tool` (C23); the migration as the second recorded one-time migration, beside the engine move.
    - 2.3 and section 7 (invariant 3): the C23 exception, named once, with its proof.
    - 2.6: Accounts' read contracts (`GetAccounts`, `GetAccountBalanceHistory`, `GetAccountBalancesOn`); Budget's retired journal members.
    - 4.1: `homeAccountIds`.
    - 4.2: `BalanceObserved` leaves the table and the stored-shape paragraph (a pointer to the new section).
    - 4.8: shortened to reconciliation (C4, C24), with accounts described in the new section.
    - 5.1: `Location` through `Accounts.Contracts`.
    - 6: imported balances are drafts in Accounts; bank import.
    - 8: the phase 2 row (the Accounts block); the money ledger in the phase C26 chose; the Later row.
    - 9: bank import and expense tracking leave out-of-scope (C21).
    - **New section 14 "Accounts context"**, so sections 1 to 13 keep their numbers. It holds the money ledger `[Later]`, C25's three stages and C27's extension points.
  - `docs/DECISIONS.md`: one row each for C21 to C27, C23 marked as the exception to rule 5.
  - CLAUDE.md:
    - "Current phase": the Accounts block, steps 15 to 22, and stage 2b as steps 23 to 33.
    - Architecture rule 5 gains a one-line pointer to the recorded exception (C23).
  - `.claude/rules/backend.md`: the accounts line (the Accounts context; `AccountsModelTests` for a new Accounts command; the Budget-to-Accounts contract query).
  - `docs/CONVENTIONS.md` solution layout: `src/Accounts`, `src/Tools`, the new test projects.
  - DESIGN:
    - 8: the Accounts tab gains a balance history per account, and the Journal shows no balances;
    - the Accounts and reconciliation line: purpose, home accounts in the bucket dialog, the Reconcile page's groups and unbudgeted line.
  - With the developer's approval of each agent file:
    - `.claude/agents/budget-ledger.md` is renamed `ledger.md` (agent `ledger`), widened to every journal-backed context: Budget and Accounts now, the money ledger and the Investments journals later (C22);
    - the `run-plan-step` table row says so.
  - The new steps' numbering note in the plan index stays.
- **Done when:** every contradiction row 15 to 24 is reflected; build and tests unchanged (no code touched).
- **Depends on:** approval. **Agent:** orchestrator.

## Result
- **Built:** docs only. Changed:
  - the plan revision (new steps 15 to 22; stage 2b renumbered 23 to 33);
  - decisions C21 to C27 and contradiction rows 15 to 24 (row 24, owner scoping and the cross-context transaction of the C23 migration, found in review);
  - ARCHITECTURE 2.1, 2.2, 2.3, 2.6, 4.1, 4.2, 4.8, 5.1, 6, 7, 8 and 9, and the new section 14 "Accounts context", worded "as planned" with the step that builds each part; steps 17 and 18 flip it to "as built";
  - DECISIONS rows C21 to C27;
  - DESIGN 8;
  - CONVENTIONS solution layout;
  - `.claude/rules/backend.md`;
  - CLAUDE.md: current phase, rule 3 (reads across contexts only through `Contracts` queries), rule 5 and rule 9 (the C23 exception).
- **Decided with the developer (13 Dec 2026):**
  - the revised step table;
  - C26: the money ledger is phase 5a, after Investments;
  - the agent `budget-ledger` is renamed `ledger` and widened to every journal-backed context and to moves of ledger types into the kernel. Steps 16 to 18 go to `ledger` on Opus, steps 20, 25, 27 and 28 on Sonnet (`.claude/agents/ledger.md`, `planner.md`, the `run-plan-step` table);
  - the window between steps 17 and 18 is accepted;
  - `EntryInfo`, `EntrySource` and `ReplayOrder` move to the kernel in step 16;
  - the plan index stays above 20 KB.
- **Review:** `code-reviewer`, two rounds. The first returned CHANGES REQUIRED (3 MAJOR: tense, owner scoping, scenario figures at steps 21 and 22; 6 MINOR; 3 NIT), all fixed. The second returned APPROVE WITH NITS; the MINOR and three NITs were fixed. One optional NIT was left as it is: the migration exception's wording also covers a future engine migration, which is intended.
- **Verified:** `git diff --check` clean; LF endings; non-ASCII counts unchanged; no file under `src/` or `tests/` touched, so the build and tests are unchanged and were not run.
- **Not verified:** CI (runs on the pull request).

*Merged as PR #98 (`2f520c2`); CI green on the pull request and on `main` (4097 tests, 3 explicit skipped).*
