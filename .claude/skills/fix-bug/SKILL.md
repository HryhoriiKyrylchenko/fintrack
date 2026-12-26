---
name: fix-bug
description: Find and fix a FinTrack bug, exception, failing test or build error, root cause first. Use when the developer reports that something is wrong, pastes a stack trace, or a build or test run fails and the cause is not obvious, and when a verification or exploratory run reports a fault.
---

# Fix a bug

There is no separate debugging agent: whoever owns the area fixes the bug, because the fix needs that area's rules.

| The fault is in | Agent |
|---|---|
| Journal entries, rules, invariants, replayed state, a ledger's storage | `ledger` |
| The Web app | `frontend-implementer` |
| Any other back-end code, scripts, CI | `backend-implementer` |
| Not known yet | `backend-implementer`, for steps 1 and 2 only; then the owner |

Work on a branch `fix/<short-name>` with its own pull request, unless the fault is in the step being built.

## Steps

1. **Reproduce.** Run the failing test or command and keep the exact error. If the fault needs the running app, use the skill `e2e-run` on a throwaway database. If it cannot be reproduced, say what was tried and stop.
2. **Find the cause.** Read the stack trace from the innermost FinTrack frame outwards, and the last changes to those files (`git log -p -- <file>`). State the most likely cause and prove it with evidence before changing anything. Worth checking early here:
   - a validator that is not registered, or a mapping case missing for an entry type;
   - "today" or a month taken in UTC instead of the owner's time zone;
   - a currency with other decimals than two;
   - a `string` component parameter without `@`;
   - a test that depends on the date, on order or on another test's data.
3. **Write the failing test first,** at the lowest level that shows the fault: a domain test for a calculation, a browser test only for what needs a browser. See it fail for the right reason.
4. **Fix the cause, not the symptom,** with the smallest change. Never skip, delete or weaken a test, switch off an analyzer, or swallow an exception.
5. **Look for the same fault elsewhere:** search for the pattern, and fix or list the other places.
6. **Verify** as the skill `finish-step` says, then `code-reviewer`.

A test that failed once and then passed is not "flaky" until its cause is known.

## Stop and report when

- the fix changes a rule, a contract, a stored format or the design: give the cause and a recommended fix;
- wrong data may already be stored: say which, and never repair stored journal entries (rule 5).

## Report

- **Cause**, in one to three sentences, with the evidence
- **Fix** and the files changed
- **Regression test:** its name, and that it failed before the fix
- **The same pattern elsewhere:** fixed, listed or none
