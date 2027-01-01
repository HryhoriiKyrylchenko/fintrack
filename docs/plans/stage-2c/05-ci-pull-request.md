# Step 5. CI: repository checks and end-to-end tests on every pull request (M)

Status: todo. Branch: `stage-2c/05-ci-pull-request`. Plan: [stage 2c](../stage-2c-plan.md).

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
