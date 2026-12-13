# Step 30. Database-side journal paging and a type filter (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/30-journal-paging`. (Step 22 before the 13 Dec 2026 revision.)
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C19](decisions.md#c19), [C22](decisions.md#c22).
- **Goal:** the Journal reads one page, not the whole journal (C19).
- **What we do (tests first):**
  - `IBudgetStore` paged read; MongoDB range query with every filter (bucket on all its fields, plan and loan with dependents, `types`); the reversal index.
  - The Budget journal holds no `BalanceObserved` since step 17 (C22), so neither the bucket filter nor the paged query has a case for observations.
  - `types` takes Budget's entry types. `BalanceObserved` is still a member of Budget's V1 `JournalEntryType` (C22: kept until a `V2`), but it is never stored there: a filter naming it is accepted and matches nothing (documented on the property; a handler test pins it). Recorded balances have their own history on the Accounts tab (`GetAccountBalanceHistory`, step 17), which is not paged: an account has a few observations a month.
  - Tests: the paged answer equals the in-memory answer of 1b on generated journals (a property against the old handler kept in the test project; the generators make no observations), owner isolation, the cursor across pages with additions in between.
  - Contract `types` additive.
- **Done when:** the pinned journal JSON unchanged except the new optional filter.
- **Depends on:** 22 (and so 17). **Agent:** `senior-implementer`.
