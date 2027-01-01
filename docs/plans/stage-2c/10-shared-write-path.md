# Step 10. One shared write path for journals (C)

Status: todo. Branch: `stage-2c/10-shared-write-path`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E19](decisions.md#e19).

- **Agent:** `ledger` on Opus
- **Depends on:** 6
- **Goal:** the order of a journal write exists once, in the kernel; nothing that is stored or answered changes.

## What we do (tests first)

**Slice 1: the kernel.** `src/Shared/FinTrack.Shared.Kernel/Ledger/JournalWritePath.cs` and its small interfaces (E19). Tests in `FinTrack.Shared.Tests` with an invented ledger of its own:
- the order: IDs, load, today, draft, draft check, repeat, rules, entries' rules, replay checks, commit; each failure stops what follows and nothing is committed;
- a repeat succeeds even when a rule would now refuse it; a changed entry, a part of a group, a longer group and new entries under a stored group ID are `entry.id_reused`;
- a conflict from the commit is passed on (the pipeline retries); the caller's cancellation is passed on;
- property test: for random groups, a repeat writes nothing and gives the same answer.

**Slice 2: the two fronts.** `JournalWriter` keeps its public methods, its replay checks (invariants 4 and 1, the limit, invariant 6 with named parameters) and `JournalWriteContext`. `AccountsJournalWriter` keeps its methods. The private copies of the shape, draft and repeat checks go.

Differences that must stay: Budget takes "today" from its own settings after loading, Accounts asks `GetOwnerSettings` after loading; each context has its own code constant with the same text; Budget lists an entry's own refusals once each when the draft names parameters.

**Docs:** ARCHITECTURE 2.3 as built, a row in DECISIONS, `.claude/rules/backend.md`, `.claude/agents/ledger.md`.

## Done when

- No existing test of `JournalWriter`, `AccountsJournalWriter` or a handler is changed (`git diff --stat main -- tests` shows only new files and the architecture tests, if they list types).
- The kernel's package references are unchanged.
- `BudgetModelTests` and `AccountsModelTests` pass once with `CsCheck_Time=20`.
- `git grep -n "IsRepeatCandidate"` finds one implementation.
