# Step 5. CI: repository checks and end-to-end tests on every pull request (M)

Status: done. Branch: `stage-2c/05-ci-pull-request`. Plan: [stage 2c](../stage-2c-plan.md).

Decisions: [E25](decisions.md#e25).

- **Agent:** `backend-implementer`; the GitHub settings by the developer
- **Depends on:** 3
- **Goal:** a broken published app or a leaked secret shows on the pull request, and the wait stays short.

## What we do

1. `ci.yml`, new job **Repository checks**: `test-hooks.mjs` and `hygiene.mjs`, with the full history. The step leaves *Build and test*. The guidance check stays there.
2. `hygiene.mjs` in CI: on a pull request against the merge base; on `main` against the previous commit. The checks for the developer's own address and home folder say "local only" there instead of comparing with the runner's user.
3. `ci.yml`, new job **End-to-end tests**, in parallel, moved from `scheduled.yml` with its installs, time limits and artifact. `scheduled.yml` loses the job and its name in `needs` of the last job.
4. The comment at the top of `ci.yml` names the required checks as they are.
5. `dependabot.yml`: `cooldown` with `default-days: 7` in all three entries.
6. `docs/CONVENTIONS.md` ("CI"), ARCHITECTURE 2.7 ("CI"), `.claude/rules/tests.md` and the skill `finish-step` where they say that the suite runs weekly.
7. **The developer, in GitHub, after the merge:** add *Repository checks* to the required checks; switch on the requirement that actions are pinned to a full commit SHA. *End-to-end tests* is not required yet. The pull request's text lists both actions. Do this right after the merge, before the next pull request: until then the hook self-test, which was part of the required *Build and test*, blocks nothing.

## The self-test covers

- `hygiene.mjs` in the CI form: a planted invented secret in an added line fails; a commit that adds and a later one that removes it fails; a clean change passes; the local-only checks are skipped by name.
- `test-weekly.mjs` still passes with the job removed.

## Done when

- The step's own pull request shows both new jobs green, and *Build and test* is shorter than before (times in the Result note).
- A pull request takes at most 8 minutes in total.
- Every `uses:` of an outside action in `.github/` is a 40-character SHA (`git grep`).
- The developer confirms both settings, or the Result note says that they are open.

## Decided during the step

- The CI form of `hygiene.mjs` is an explicit flag, `--ci`, not read from the environment: a `CI` variable on the developer's machine would switch the check for their own address off without a word.
- On `main` the workflow compares with `HEAD^1`, the first parent: it covers every commit that a merge brought in. Everywhere else the default base of the script is the merge base with `origin/main`.
- Accepted limits of the check on `main`, because the pull request's run has checked the same commits before:
  - After "rebase and merge", `HEAD^1` covers only the last commit. Every merge so far was a merge commit.
  - GitHub drops a run that still waits when a newer one queues on `main`, so quick merges can leave one unchecked there.
- Unchanged: the check of each commit shows no patch for a merge commit. What only a conflict resolution adds is found by the comparison of the whole branch, unless a later commit removes it again.

## Result

- **Built:**
  - `ci.yml` has the jobs *Repository checks* (hook self-test, then `hygiene.mjs --ci` over the full history) and *End-to-end tests*, moved unchanged from `scheduled.yml`. The self-test left *Build and test*.
  - `hygiene.mjs --ci [base]` names the two checks that are local only and skips them. An unknown option is refused; before, it was taken for a base.
  - `dependabot.yml`: a cooldown of 7 days in all three entries.
  - Docs: ARCHITECTURE 2.7, CONVENTIONS, CLAUDE.md, `.claude/rules/tests.md`, skills `finish-step` and `e2e-run`.
- **Found in review:** round 1 CHANGES REQUIRED, round 2 APPROVE, then round 3, on the fix of row 12, CHANGES REQUIRED for this note only: it stated an inference as a fact and left out checks. The comment in `ci.yml` named two required checks, from the orchestrator's brief, but the ruleset has seven; it names all seven now. The times of before the step were mixed from two runs.
- **Found by the first CI run:** *End-to-end tests* failed 1 of 18, scenario row 12. MudBlazor draws the net worth chart, measures the labels of its Y axis and draws it again about 200 ms later; the second point then moved away from under the pointer of the test, and its tooltip closed. The fault is in the test, not in the app. `src/`, the suite, `run-e2e.ps1` and the package versions are the same as in the run by hand on `f066950` that passed; the runner image is newer. That the timing differed is inferred, not measured.
  - The test waits for the second drawing now, and its assertions are unchanged. Proven by the browser trace and by provoking the race: red without the wait, green with it. The provocation is not kept as a test.
  - A user would meet this only by resting the pointer on a point in that moment, and moving the mouse should bring the tooltip back: expected from the code, not tried.
- **Verified:** `verify.ps1` passed on the final content: 700 of 700 hook checks (689 before; 702 on Linux in CI), hygiene clean, guidance 0 findings, Release build 0 warnings, 5421 tests, 0 failed, 21 skipped, Sonar 0 findings. The end-to-end suite passed locally with the final code: 18 of 18. Five breaks of `hygiene.mjs`, one at a time in a copy outside the repository, were each caught by the full self-test. Every `uses:` of an outside action is a 40-character SHA.
- **Times, second CI run (`d2bdc2e`), all jobs green:** *Repository checks* 105 s, *Build and test* 143 s, *End-to-end tests* 351 s (18 of 18, the fix of row 12 included), the whole run 5 min 54 s.
- **Times, first CI run of the pull request (`2e7ceb7`):** *Repository checks* 107 s, *Build and test* 195 s, *End-to-end tests* 438 s with its failed test, the whole run 7 min 22 s.
- **Times before the step:** *Build and test* 268 s on the pull request of step 4 (`6a6da72`), of it 90 s the self-test; the end-to-end job 337 s (run by hand on `f066950`).
- **Not verified:** that row 12 still fails on a wrong amount or month was read in the code, not tried with a mutation. That Dependabot accepts `cooldown` shows only after the merge. The run of *Repository checks* on `main` with `HEAD^1` shows only after the merge; the self-test covers that case.
- **Open, for the developer, right after the merge:** add *Repository checks* to the required checks, and switch on the requirement that actions are pinned to a full commit SHA. Until the first is done, a broken hook blocks no merge.
- *Merged as PR #159 (`526ba3e`); CI green on the pull request and on `main` (5421 tests, 21 explicit skipped; end to end 18 of 18).*
- **Both GitHub settings are on** (the developer, 1 Jan 2027; read back with the API at the start of step 6): *Repository checks* is a required check, and actions must be pinned to a full commit SHA.
