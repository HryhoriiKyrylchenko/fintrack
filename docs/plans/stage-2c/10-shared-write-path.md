# Step 10. One shared write path for journals (C)

Status: done. Branch: `stage-2c/10-shared-write-path`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E19](decisions.md#e19).

- **Agent:** `ledger` on Opus
- **Depends on:** 6
- **Goal:** the order of a journal write exists once, in the kernel; nothing that is stored or answered changes.

## What we do (tests first)

**Slice 1: the kernel.** `src/Shared/FinTrack.Shared.Kernel/Ledger/JournalWritePath.cs` and its small interfaces (E19). Tests in `FinTrack.Shared.Tests` with an invented ledger of its own:
- the order: IDs, load, today, draft, draft check, repeat, rules, entries' rules, replay checks, commit; each failure stops what follows and nothing is committed;
- a repeat succeeds even when a rule would now refuse it; a changed entry, a part of a group, a longer group and new entries under a stored group ID are `entry.id_reused`;
- a conflict from the commit is passed on (the pipeline retries); the caller's cancellation is passed on;
- property test: for random groups, a repeat writes nothing and gives the same answer;
- a failure of the rules hides the entries' own refusals; those are all collected, the first entry's first, and listed once each only when the draft asks for it;
- an ID that is stored, while the new draft's entry cannot be built, is `entry.id_reused`, not the entry's own refusal; a failed draft wins over the repeat check;
- bugs throw: `ArgumentException` with `ParamName` `entryIds` or `groupId` for the shape of the IDs, `InvalidOperationException` for a draft that does not match them;
- the one commit holds the ledger's name, the expected version, the entries in order and the documents to save.

Its shape, completing E19 from the code:
- The context also gives the ledger's name and its own code for a reused ID. The kernel's `ErrorCodes` does not change (`ErrorCodesTests` is an exact list).
- The draft's result carries the mutable documents to save in the same commit: Budget's new `Unallocated` buckets, which exist only once the draft has run; none in Accounts. No events: neither writer has any today. `JournalDraft` and `AccountsDraft` keep their public shape.
- The context's "today" function returns the day and the moment of recording together.
- The entry interface is a new generic one in `Ledger/`. `IJournalEntry` stays as it is, because existing test entries implement it. The size of a group is a method of the snapshot, not stored state.
- The writers keep their constructors and build the path themselves; it is not injected.

**Slice 2: the two fronts.** `JournalWriter` keeps its public methods, its replay checks (invariants 4 and 1, the limit, invariant 6 with named parameters) and `JournalWriteContext`. `AccountsJournalWriter` keeps its methods. The private copies of the shape, draft and repeat checks go.

Differences that must stay:
- Budget takes "today" from its own settings after loading, Accounts asks `GetOwnerSettings` after loading.
- Budget reads the clock once, after loading: "today" and `RecordedAt` come from the same instant. Accounts reads `RecordedAt` after the answer of `GetOwnerSettings`. A new test of `JournalWriter`, in a new file, uses a clock that moves on each reading: `FakeClock` stands still, so no existing test would notice a second reading.
- Each context has its own code constant with the same text.
- Budget lists an entry's own refusals once each when the draft names parameters.
- Budget checks the number of `EntryParameters` lists right after the draft, before the repeat check. That check stays in the front.

**Docs:** ARCHITECTURE 2.3 as built (it replaces "Planned in plan 2c"), the row of E19 in DECISIONS only if the built shape differs from it, `.claude/rules/backend.md`, `.claude/agents/ledger.md`.

## Done when

- No existing test of `JournalWriter`, `AccountsJournalWriter` or a handler is changed (`git diff --name-only --diff-filter=a main -- tests` prints nothing).
- The kernel's package references are unchanged (`git diff main -- src/Shared/FinTrack.Shared.Kernel/FinTrack.Shared.Kernel.csproj` prints nothing).
- `BudgetModelTests` and `AccountsModelTests` pass once with `CsCheck_Time=20`.
- The shape, draft and repeat checks have one implementation: `git grep -lE "IsRepeatCandidate|CheckShape" -- src` prints only `JournalWritePath.cs`.

## Checked before the step

`plan-reviewer` (2 Jan 2027): APPROVE, 8 MINOR findings. The code answers all of them, and they are worked into the text above.

## Decided during the step

- **The replay checks are on the draft's result,** not a function given to the path once: Budget's checks need the new `Unallocated` buckets and the entries' parameters, which exist only once the draft has run. The property has no default, so a context without checks writes `null`. This completes E19's shape and needs no new row in DECISIONS.
- **A draft with two bugs at once** (entries that do not match, and a wrong number of `EntryParameters` lists) now reports the second one first. Both are an `InvalidOperationException` that only a bug in a handler can cause.
- **One file per interface,** as elsewhere in the kernel: `IJournalWriteEntry.cs` and `IJournalWriteState.cs` beside `JournalWritePath.cs`.

## Result

Done 2 Jan 2027. The order of a journal write exists once, as `JournalWritePath` in the kernel; `JournalWriter` and `AccountsJournalWriter` are thin fronts over it. Nothing that is stored or answered changed.

- **Built:**
  - The path with `IJournalWriteEntry` and `IJournalWriteState`. The two entry base classes and the two snapshots implement them with members they had; only `GroupSize` is new, and it counts `FindGroup`.
  - Budget's replay checks moved as they were into `CheckReplay` of its front.
  - 45 new tests in new files: 42 for the path, with an invented ledger, and 3 that pin how the fronts read the clock and when Budget checks the number of `EntryParameters` lists. The 3 also passed on the old writers.
- **Small differences, only for a bug in a handler:** see "Decided during the step"; also, when `entryIds` and `draft` are both null, the exception names `draft`, not `entryIds`.
- **Docs:** ARCHITECTURE 2.3, `.claude/rules/backend.md`, `.claude/agents/ledger.md` (the limit was missing in its order of checks) and `.claude/agents/code-reviewer.md`.
- **Verified:**
  - `verify.ps1`: 5591 tests, 0 failed, 46 skipped (explicit), 0 warnings, Sonar 0 findings.
  - `BudgetModelTests` and `AccountsModelTests` passed once with `CsCheck_Time=20`.
  - No existing test and no csproj changed.
  - Five hand mutations, all caught: rules before the repeat check, a repeat without the size of the group, and a commit without its saves (`FinTrack.Shared.Tests`); a second reading of the clock, and no replay checks (`FinTrack.Budget.Application.Tests`). The third and the fourth are each caught by one test there.
  - `code-reviewer`: APPROVE, no findings. It compared the old writers with the path check by check.
- **Not verified:** no end-to-end run was made for this step, which asks for none; the browser suite runs on the pull request.
- **Seen, not changed:** Accounts reads the clock twice, for "today" and for `RecordedAt`, so at midnight the two can fall on different days. That was so before.
- *Merged as PR #166 (`de80495`); CI green on the pull request and on `main` (5591 tests, 46 explicit skipped).*
