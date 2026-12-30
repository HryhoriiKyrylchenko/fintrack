# Step 32d. End-to-end suite: UI behaviour and the exploratory mode (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: done. Branch: `stage-2/32d-e2e-behaviour`.
Index and rules for every step: [../stage-2-plan.md](../stage-2-plan.md). Decisions: [C29](decisions.md#c29).
- **Goal:** faults that only a browser shows, and that were met before, cannot come back unnoticed; exploratory sessions can use the suite's helpers.
- **What we do:**
  - **Explicit tests in `Behaviour/`,** on one app and one database of their own. Data is prepared through the Api (allowed here, unlike in 32c); each test creates its own buckets and depends on no other. Playwright's request interception delays or drops answers.
    1. A dialog stays open while it saves: with a held answer, Escape and a click outside do nothing; a refusal is shown in the dialog; then Escape closes it (`5f23a2d`).
    2. At 360 px, each label of the bottom navigation can be tapped after *More* was opened and closed (`30e3e46`).
    3. Two quick clicks on *Confirm and save* write one entry.
    4. A lost answer: the request reached the Api, the answer is dropped, the owner tries again, and the journal holds one entry.
    5. The Api does not answer: the page says so and offers a retry, and the retry works once it answers.
    6. Rates never available: amounts per currency stay, the converted total gives its reason.
    7. A reload and a direct link keep the page and its filters where the address holds them.
    8. The locale changes to `de-DE`: numbers and dates follow it, month names stay English (`36ae609`).
    9. JPY: no decimals anywhere on the way from the form to the Overview; `10.5` is refused (C28).
    10. The Journal's type filter and *Load more* give each entry once (C19).
    11. A deposit made with the keyboard only; when the dialog closes, the focus is back on the page.
    - Calculations stay in the domain tests. A test that repeats one is left out.
  - **Exploratory mode:** `tests/FinTrack.E2E.Tests/Explore/` is ignored by git (one line in `.gitignore`). A session writes its charters there as explicit tests, so it uses the same fixture, with its safety rules, and the same page helpers. The files are deleted at the end; a check worth keeping moves to `Behaviour/`.
  - **The skill `e2e-run` and its scripts stay** (`e2e-session.ps1`, `checks.mjs`, `screenshot.mjs`; workflow step W4). They check and photograph the development build in seconds, without a build or a publish, which is what a Web step needs for layout at 360 and 1280 px. The suite replaces only the clicking through of scenario rows. The exploratory mode is for what needs Playwright, such as delayed or lost answers; everything else can use `checks.mjs`. Ask again at the end of phase 3 whether both are still used.
  - **Docs:** the skill `e2e-run` (when to use the suite, when `e2e-session.ps1`; a section "Exploratory session" with the format of a charter and of a finding); `finish-step` item 5 (the suite may be run when a step changes a covered page; it is not required); `.claude/agents/test-writer.md` (a fourth job: an exploratory session); `.claude/rules/tests.md`; CONVENTIONS.
- **Prove that the tests can fail:** put each of the two old faults back (`5f23a2d` in one dialog, the CSS of `30e3e46`) and see tests 1 and 2 fail; the same for one more test of the agent's choice.
- **Done when:** the whole suite is green three times locally and once in CI (`workflow_dispatch`); a file in `Explore/` runs with `run-e2e.ps1 -Filter` and `git status` does not show it; the suite's total time is recorded.
- **Depends on:** 32b, and 32c for the page helpers. **Agent:** `test-writer`; docs, the skills and the agent file by the orchestrator.

## Decided during the step

1. **One class `BehaviourTests`,** partial, one file per subject: one class is one app and one database. The settings are saved again before every test, so a test that changes the locale cannot disturb another.
2. **Test 3 asserts one POST as well as one entry.** The Api writes one entry for one ID, so the entry alone would not show that the button's guard is broken.
3. **Test 10, "type filter":** the only one in the UI is the switch "Show entries that move no money".
4. **Test 11, "the dialog":** the deposit is a page, so the focus is checked after the date popup in the form and after "Reverse" on the Journal.
5. **Test 7 covers a selection of what the UI writes to the address:** the Journal's bucket, the Reports' month, the Bucket history tab with its period and bucket, and the Accounts tab. Not covered: the Journal's plan and loan (`planId`, `loanId`), the day on Reconcile (`asOf`), and the Reports' other tabs with their periods. The Journal's period and its switch, and the Reports' "Show as table", are not in the address and are lost on a reload: not a fault by this step's wording.
6. **Test 9:** in a Polish locale `10.5` is refused as not a number, and `10,5` because JPY has no decimals. The test holds both messages.
7. **No converted figures of past days in `Behaviour/`:** the harness deletes the stored rates but not the record of the days covered (`ref_fx_rate_ranges`). The harness stays as it is.
8. **The old faults are put back in a copy of the working tree** in the temp folder, whose own `run-e2e.ps1` publishes and tests it. `src/` and the gates stay as they are.
9. **Two findings about the app are not fixed here** (no app code in this step); they are in step 33's list "Open from earlier steps".
10. **Test 8 also saves `en-US`:** Polish and German write dates alike, so only a third locale shows that a date follows the setting.
11. **After the first review** (CHANGES REQUIRED, content `6e35f9bf546c`): the Reports test has a second, older bucket, because the app falls back to the oldest one when the address names none; test 8 as in 10; S1117 fixed; an unused member of `Interception` removed. `BehaviourTests` then ran once with the publish: total 13, failed 0, 2 min 18 s. The three runs of the whole suite are from before these fixes.

## Result (29 Dec 2026)

- **Built:**
  - `BehaviourTests` in `tests/FinTrack.E2E.Tests/Behaviour/`: 13 explicit tests for the 11 behaviours (behaviour 7 has three), with `Seed` (data through the Api) and `Interception` (held, lost and missing answers); the page helpers `JournalPage`, `SettingsPage` and `Keyboard`.
  - The exploratory mode: `Explore/` is ignored by git.
  - Docs: the skill `e2e-run` ("Which tool", section 5), `finish-step` item 5, `.claude/agents/test-writer.md` (job 4), `.claude/rules/tests.md`, CONVENTIONS.
  - Nothing in `src/` changed.
- **Settled during the step:** the list above.
- **Found on the way:**
  - In the app, not fixed here: "Add entry" loses the focus, and the text after a lost answer. In the harness, not fixed here: a page that hangs also hangs the run. All three are in step 33's list "Open from earlier steps".
  - In the new tests, fixed: the address of Reports carries `?month=`; tests 3 to 6 prepared data before the settings were saved; the accessible name of a required field ends with an asterisk.
- **Found in review:** two rounds. The first asked for changes (decision 11); the second approved content `9a7e5130a61b` with one MINOR, old figures in the handover text that this note replaces.
- **Verified:**
  - `verify.ps1` on `9a7e5130a61b`: total 5389, failed 0, skipped 18 (15 of them this suite); hooks 558 of 558; 0 warnings; Sonar 0 findings.
  - The whole suite three times in a row with Edge, before the review's fixes: total 15, failed 0 each; 4 min 59 s, 4 min 58 s and 5 min 29 s for the tests, without the publish. After the fixes `BehaviourTests` alone, once: total 13, failed 0, 2 min 18 s. `StartTests` and the scenario use none of the files that the fixes changed.
  - In CI, with Chrome on Linux: the job "End-to-end tests" of the manual run 52611936619 on this branch (pull request #149): total 15, failed 0, 3 min 46 s for the tests, 6 min for the job. The behaviour tests ran in another order than in the local runs. The run's mutation jobs that were still going were cancelled.
  - A charter in `Explore/` ran with `run-e2e.ps1 -Filter` (total 1, passed), and `git status` did not show it.
  - The tests can fail: five hand mutations in a copy of the tree, each caught by the expected test only, the other 12 green each time:

    | Mutation | Caught by | At |
    |---|---|---|
    | `5f23a2d`: `BucketDialog` can be closed while it saves | test 1 | the dialog's button is gone |
    | `30e3e46`: the padding is back on the closed *More* sheet | test 2 | the tap on "Plans" does not open it |
    | both guards of "Confirm and save" removed | test 3 | two POSTs; there was still one entry (decision 2) |
    | `BucketChoices.Resolve` always gives the first bucket | test 7, Reports | choosing the bucket, before the reload |
    | the Reports page ignores `?bucket=` when it is loaded | test 7, Reports | the heading after the reload |
- **Not verified:**
  - The whole suite in one local run after the review's fixes (CI ran it on the final code).
  - That tests 4 to 6 and 8 to 11, the other two of test 7, and the direct-link half of the Reports test can fail: by reading only (`code-reviewer`).
  - The addresses that decision 5 names as not covered.
  - Each test alone; a run across midnight in Warsaw, which unlike the scenario has no guard; the new tests at phone width, except test 2.
- *Merged as PR #149 (`2683252`); CI green on the pull request and on `main` (5389 tests, 18 explicit skipped).*
