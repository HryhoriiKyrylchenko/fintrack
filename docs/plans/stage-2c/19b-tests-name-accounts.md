# Step 19b. Tests and seeds name accounts (M)

Status: todo. Branch: `stage-2c/19b-tests-name-accounts`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E5](decisions.md#e5) (expand phase).

- **Agent:** `test-writer`
- **Depends on:** 19
- **Goal:** step 20 can require accounts without touching about 100 test files at the same time. No change in `src/`.

## What we do

1. Give the builders and helpers a default account per currency: the fakes and builders of `Budget.Domain.Tests` and `Budget.Application.Tests`, the fixtures of the Infrastructure and Api tests, `ReplaySpeedTests`, the Web tests, `Seed.cs` of the suite. Prefer one helper per project to edits in each test.
2. Tests that build entries directly name an account.
3. **What stays without one,** in a list in the Result note: tests about the place `null`, about old stored shapes, and about optional request members. Step 20 deletes or turns them.
4. No expected figure changes. If one does, stop and report it: it is a finding, not something to adjust.

## Done when

- `git diff --stat main -- src` is empty.
- The test total is unchanged, or higher.
- With a temporary local change that makes `accountId` required, only the listed tests fail or do not compile (count in the Result note; the change is not committed).
