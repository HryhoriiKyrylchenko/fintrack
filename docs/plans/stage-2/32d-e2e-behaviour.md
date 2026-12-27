# Step 32d. End-to-end suite: UI behaviour and the exploratory mode (M)

Phase 2, Stage 2b: charts, goals, automatic allocation. Status: todo. Branch: `stage-2/32d-e2e-behaviour`.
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
