---
name: e2e-run
description: Run FinTrack end to end on a throwaway MongoDB database (e2e-session.ps1, Api :7071, Web :5180), seed or click through scenario rows, take UI screenshots, then clean up; also how to run an exploratory session with the end-to-end suite's helpers. Use when a plan step or task asks for an end-to-end check, a manual UI check, screenshots of the running app, or an exploratory session.
---

# End-to-end run on a throwaway database

The real database `fintrack` and its restored copies (`fintrack_restored_*`) hold the developer's data. **Never** read from them, write to them or drop them in a check. The hook `.claude/hooks/bash-guard.mjs` blocks Mongo tools that name any database but a throwaway one (`fintrack_e2e_*` and the test fixtures' prefixes) or pick databases with a wider filter, and starting the Api unless the same command sets `Mongo__DatabaseName` to a `fintrack_e2e_*` name.

## Which tool

| Need | Use |
|---|---|
| Layout and screenshots of a Web step; scenario rows of a step; stored documents | `e2e-session.ps1` with `checks.mjs` (sections 1 to 4): the development build, no publish |
| The regression check of phase 2's scenario and the known browser faults | the suite: `pwsh scripts/run-e2e.ps1` (rules: `.claude/rules/tests.md`). In CI on every pull request, and on demand before the push when a step changes a page that it covers |
| Looking for unknown faults that need delayed, lost or missing answers, or the published apps | an exploratory session (section 5) |

Never run two of them at the same time: each builds.

## 1. Start

Make sure that no build or test run is in progress in the repository (CS2012), and that no agent is about to build. Then, with `run_in_background` (45 seconds to 2.5 minutes, it builds the app):

```
pwsh .claude/skills/e2e-run/scripts/e2e-session.ps1 start -Label 32b
```

- It generates the database name (`fintrack_e2e_32b_<time>`), starts the app on it, proves that the Api really uses it, and returns while the app keeps running: Api `http://localhost:7071/api/v1/`, Web `http://localhost:5180`. No parameter can choose another database.
- Rates are offline unless you give `-LiveRates`; use that only where the check is about rates.
- When it fails, it prints the end of the log and has already cleaned up. Never start `run-local.ps1` by hand for a check.
- `status` shows the database, the log and whether both answer.

## 2. Check

Write one `.mjs` script per group of rows in the scratchpad. The helpers are `scripts/checks.mjs` and `scripts/browser.mjs` in this skill's folder; do not write an Api client, a check function or a browser driver again. If they lack something that the next run will need too, say so in the report.

```js
import { addOpeningBalance, api, browser, check, createBucket, equal, finish, journal, money, newId, saveSettings, sheet, shots, stored }
    from "file:///<repository>/.claude/skills/e2e-run/scripts/checks.mjs";

await saveSettings();                                         // each seed is a check of its own
const id = await createBucket({ name: "Cushion", currency: "PLN" });
await addOpeningBalance({ bucketId: id, amount: "1234.50", currency: "PLN", occurredOn: "2026-03-02" });

const answer = await api("POST", "<route>", { id: newId(), amount: money("9999.00", "PLN") });
equal("it is refused", answer.code, "<code from the step>");  // also: status, params, json, text

const page = await (await browser()).page({ route: "buckets", width: 360, theme: "dark" });
await page.waitText("Cushion");
check("the page shows the name", (await page.text()).includes("Cushion"));
check("no fault on the page", page.exceptions.length === 0 && !(await page.errorVisible()));

equal("one entry", (await journal()).length, 1);              // all pages of the journal
equal("one bucket stored", stored("budget_buckets", { _id: { $uuid: id } }).length, 1);
await sheet(await shots("buckets", { dir: "<scratchpad>/shots", wait: "Cushion" }), "<scratchpad>/sheet.png");
finish();                                                     // required; it also closes the browser
```

- The rows are in `docs/plans/stage-<phase>/scenario.md`. Amounts are strings, and IDs come from `newId()`. Take the expected values from the step and the contract, never from what the app answers.
- A page also has `click(text)`, `type(label, text)`, `tap(x, y)`, `eval(js)`, `openList(label, { at })` and `shot(file)`. The browser is reused, so many pages in one script are cheap.
- A failing check may be the script's own fault. Read every failure, and the passes too, before trusting them. Report them as "N checks, all passing", or name each one that failed. A script that does not reach `finish()` has failed, or hangs while its browser is open.
- UI: **check figures and behaviour as text, and use screenshots for layout only.**
  - *As text* (figures, labels, which buttons exist, what a flow leads to): `page.text(selector)`. White space and no-break spaces are collapsed, and a selector that matches nothing is an error. An open dialog is outside the main content (`.mud-dialog`). One width and theme is enough.
  - *As screenshots* (overflow, alignment, overlap, contrast, theme): `shots` takes a state of a page at 360 and 1280 px, in light and dark. Take a few key states of each changed page.
  - *Lists on a low screen:* `openList` on a page of 360 x 560 px names the rows that cannot be reached and what covers them, such as the bottom navigation.
  - A UI step needs both: passing text checks do not replace the screenshots.
  - Look at the sheet first, then open the images that need a closer look. Every state must have been seen.
  - Screenshots stay in the scratchpad, never in the repository.
- One quick picture without a script: `node .claude/skills/e2e-run/scripts/screenshot.mjs --url http://localhost:5180/<route> --out <file>.png --width 360 --theme dark --wait "<text>" [--click "a >> b"]` (options at the top of the file).

## 3. Clean up (always, also after a failure)

```
pwsh .claude/skills/e2e-run/scripts/e2e-session.ps1 stop
```

It stops only what the session started, waits until ports 7071 and 5180 are free, drops the session's database and checks that it is gone. It can be run twice. If it says that it did not drop the database, do what it says and run it again; never drop it while the app runs.

## 4. Report

In the step's Result note, give:
- the database name;
- the rows run and the number of checks;
- the widths and themes seen;
- that `e2e-session.ps1 stop` ended without an error;
- what was not checked.

## 5. Exploratory session

It looks for faults that no test knows yet, with the suite's fixture, its safety rules and its page helpers. Sections 1 to 4 do not apply: `run-e2e.ps1` starts, stops and drops everything itself. The brief gives the charters and the limit on them and on tokens. Stop at the limit and say what was not reached.

1. Write one class per charter in `tests/FinTrack.E2E.Tests/Explore/`, which git ignores. It derives from `E2ETest`, and each test is `[Fact(Explicit = true)]`, as in `Behaviour/`: preparation through the Api, held or lost answers with the helpers there, elements with those in `Pages/`. Invented amounts only.
2. Start each class with its charter: "Explore <what> with <which data or conditions> to find <which kind of fault>".
3. Run `pwsh scripts/run-e2e.ps1 -Filter <class>` in the background. Add `-SkipPublish` while `src/` has not changed since the last publish.
4. Read what the page shows (text, screenshots in the scratchpad) and follow what looks odd. An assertion is only useful for what you already expect.
5. At the end, delete the folder `Explore/`: its files are compiled into the test project, and a full run of the suite would run them. Propose the checks worth keeping: a test in `Behaviour/` only for what needs a browser, otherwise a test at the lowest level that shows the fault.

**A finding** has:
- a title and the charter;
- the steps from an empty database, with the data;
- what was expected, and the rule or document that says so;
- what happened, with a screenshot or the text;
- how often it happened (n of m tries).

Without a rule or document behind the expectation it is a question or a wish: list it as one. Change no production code.
