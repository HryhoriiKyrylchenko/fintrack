// Self-test of gate.mjs, scripts/dev/hygiene.mjs and scripts/dev/verify.ps1 (needs pwsh), called by test-hooks.mjs;
// the sections of test-workflow.mjs (the scripts of the orchestrator), test-e2e.mjs (the end-to-end session and its
// checks), test-mutate.mjs (hand mutations), test-guidance.mjs (the check of the guidance files), test-sonar.mjs
// (scripts/dev/sonar-check.ps1), test-weekly.mjs (the issue of the weekly run) and test-usage.mjs (the cost record) run
// with them. Each section works in a throwaway
// git repository of its own in the temp folder, with copies of the hooks, so the sections run at the same time
// and never touch this repository or its gates.
//   node .claude/hooks/test-gate.mjs <section>      prints one JSON line per check: [name, passed, detail]

import { execFileSync, spawnSync } from "node:child_process";
import { appendFileSync, copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir, userInfo } from "node:os";
import { delimiter, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { e2eChecks, e2eRefusals, e2eSession } from "./test-e2e.mjs";
import { guidanceCheck } from "./test-guidance.mjs";
import { mutateCopy, mutateLeftovers, mutateOutcomes, mutateRecordedCall, mutateRefusals, mutateStarts } from "./test-mutate.mjs";
import { sonarCheck } from "./test-sonar.mjs";
import { tokenUsage } from "./test-usage.mjs";
import { weeklyIssue } from "./test-weekly.mjs";
import { stepContext, workflowReport } from "./test-workflow.mjs";

const here = dirname(fileURLToPath(import.meta.url));
// What the stub dotnet of verify.ps1 prints when the tests pass, and what a run that leaves nothing out calls:
// without a Debug build of its own, because a changed .cs file makes the Sonar check build.
const passing = "'total: 3'; 'failed: 0'; 'skipped: 0'";
const everything = "build,test,sonar";
const withDebugBuild = "build,test,build,sonar";

// They start in this order, several at a time: the longest first, as measured under that load, so that no long one
// starts late and sets the length of the whole self-test.
const sections = {
    shortRuns, mutateRecordedCall, debugBuild, shortRunRecords, e2eSession, selfTestTrigger, pushes, stepContext,
    e2eRefusals,
    subagentCommands: (repo, check) => commands(repo, check, true),
    mainCommands: (repo, check) => commands(repo, check, false),
    mutateLeftovers, hygiene, e2eChecks, contextSize, sonarCheck, reviews, verifyScript, sonarExit, mutateOutcomes,
    mutateCopy, mutateStarts, guidanceCheck, mutateRefusals, weeklyIssue, edits, workflowReport, tokenUsage,
};
export const sectionNames = Object.keys(sections);

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const repo = mkdtempSync(join(tmpdir(), "fintrack-hooktest-"));
    try {
        prepare(repo);
        await sections[process.argv[2]](repo, (name, passed, detail) => console.log(JSON.stringify([name, passed, detail])));
    } finally {
        rmSync(repo, { recursive: true, force: true, maxRetries: 5 });
    }
}

function prepare(repo) {
    for (const dir of [".claude/hooks", "scripts/dev", "src", "docs/plans"]) mkdirSync(join(repo, dir), { recursive: true });
    for (const name of ["gate.mjs", "shell-parts.mjs"]) copyFileSync(join(here, name), join(repo, ".claude/hooks", name));
    copyFileSync(join(here, "../../scripts/dev/hygiene.mjs"), join(repo, "scripts/dev/hygiene.mjs"));
    write(repo, ".gitignore", ".claude/state/\n.claude/metrics/\n");
    write(repo, "src/a.cs", "class A;\n");
    git(repo, "init", "-q", "-b", "main");
    for (const [key, value] of [["user.name", "Test"], ["user.email", "someone@work.test"], ["core.autocrlf", "false"], ["commit.gpgsign", "false"]]) git(repo, "config", key, value);
    commit(repo, "base");
    git(repo, "switch", "-q", "-c", "stage-9/01-x");
    write(repo, "src/a.cs", "class A { }\n");
    commit(repo, "change");
}

// Who may run which command. The branch has a change without gates.
function commands(repo, check, bySubagent) {
    const gh = "\"/c/Program Files/GitHub CLI/gh.exe\"";
    const cases = [
        // [command, subagent, expected exit code, tool]
        ["git status && git diff main...HEAD | head -50", true, 0],
        ["git --no-pager log -p -- src/a.cs", true, 0],
        ["git branch --show-current; git branch -a; git stash list; git config --get user.name", true, 0],
        ["git show HEAD:src/a.cs > C:/tmp/a.cs 2>&1", true, 0],
        ["dotnet test --project tests/X -c Release", true, 0],
        ["grep -rn \"git push\" docs", true, 0],
        ["echo 'git commit -m x'", true, 0],
        [`${gh} pr view 1`, true, 0],
        [`${gh} api repos/x/y/pulls/1`, true, 0],
        ["git add src/a.cs", true, 2],
        ["git commit -m \"x\"", true, 2],
        ["dotnet build && git commit -am x", true, 2],
        ["git -C src checkout -- a.cs", true, 2],
        ["git -c core.pager=cat restore src/a.cs", true, 2],
        ["git stash", true, 2],
        ["git branch -D x", true, 2],
        ["git branch new-one", true, 2],
        ["git push -u origin stage-9/01-x", true, 2],
        ["bash -c \"cd src && git reset --hard\"", true, 2],
        ["echo \"$(git stash pop)\"", true, 2],
        ["if true; then git clean -fd; fi", true, 2],
        [`${gh} pr create --title x`, true, 2],
        [`${gh} api repos/x/y/issues -f title=x`, true, 2],
        ["& 'C:\\Program Files\\GitHub CLI\\gh.exe' pr comment 1 --body x", true, 2, "PowerShell"],
        ["git log --oneline -3; git status", true, 0, "PowerShell"],
        ["$o = git commit -am x", true, 2, "PowerShell"],
        ["$o = git log -3; [void](git status)", true, 0, "PowerShell"],
        ["timeout 60 gh pr merge 1", true, 2],
        ["gh -R a/b pr view 1; gh pr -R a/b view 1", true, 0],
        ["grep -rn 'run `git push` later' docs", true, 0],
        // The main session: commits are free here, publishing is not
        ["git add -A && git commit -m \"feat: x\"", false, 0],
        ["git commit -F - <<'EOF'\nfeat: x\n\ngit push and gh pr merge come later\nEOF", false, 0],
        ["git commit -m \"$(cat <<'EOF'\ndocs: x\n\nA `git push` needs both; nobody runs `gh pr merge 1`.\nEOF\n)\"", false, 0],
        ["gh pr view 1 --json \"$(cat <<'EOF'\nBlocks `git commit` with a push.\nEOF\n)\"", true, 0],
        ["git commit -m \"$(git push)\"", false, 2],
        ["git switch -c stage-9/02-y", false, 0],
        ["git fetch --prune", false, 0],
        ["git push -u origin stage-9/01-x", false, 2],
        ["git push", false, 2],
        ["git push origin HEAD:stage-9/01-x", false, 2],
        ["GH=gh; \"$GH\" pr create --base main --title x", false, 2],
        [`${gh} pr create --title "x" --body-file b.md`, false, 2],
        ["git push --dry-run", false, 0],
        ["git push origin --delete stage-9/00-w", false, 0],
        ["git push origin :stage-9/00-w", false, 0],
        ["gh pr list && gh run watch 1", false, 0],
        ["$url = gh pr create --title x", false, 2, "PowerShell"],
        ["$out = git push 2>&1", false, 2, "PowerShell"],
        ["$r = gh pr merge 1 --merge", false, 2, "PowerShell"],
        ["timeout 60 git push", false, 2],
        ["env A=1 git push", false, 2],
        ["command git push && nohup git status", false, 2],
        ["x=`git push`", false, 2],
        ["git commit -m 'later: `git push`'", false, 0],
        ["gh pr new --title x", false, 2],
        ["gh pr -R a/b create --title x", false, 2],
        ["gh --repo a/b pr merge 1", false, 2],
        ["gh pr merge 1 --merge", false, 2],
        [`${gh} pr merge 1 --auto --merge`, false, 2],
        ["gh api -X PUT repos/x/y/pulls/1/merge", false, 2],
        ["& \"C:/Program Files/GitHub CLI/gh.exe\" pr merge 1", false, 2, "PowerShell"],
        ["node .claude/hooks/gate.mjs record pass 1234", false, 2],
        ["node .claude/hooks/gate.mjs status", false, 0],
        ["node .claude/hooks/gate.mjs record pass 1234 5678 full clean", false, 2],
        ["node \".claude/hooks/gate.mjs\" record pass 1234 5678 full clean", true, 2],
        ["node .claude/hooks/gate.mjs full-pass 1234 && node .claude/hooks/gate.mjs context", false, 0],
    ];
    for (const [command, subagent, expected, tool = "Bash"] of cases) {
        if (subagent !== bySubagent) continue;
        const { status, stderr } = hook(repo, { hook_event_name: "PreToolUse", tool_name: tool, tool_input: { command }, ...(subagent ? { agent_id: "a1", agent_type: "ledger" } : {}) });
        const reason = expected === 0 || !/pr merge|--repo a\/b pr merge|\/merge\b/.test(command) || stderr.includes("only the developer merges");
        check(`gate: ${subagent ? "subagent: " : ""}${command.split("\n")[0]}`, status === expected && reason && !stderr.includes("the gate itself failed"), `exit ${status}, expected ${expected}. ${stderr.trim()}`);
    }
    for (const [tool, expected] of bySubagent ? [] : [["mcp__plugin_github_github__merge_pull_request", 2], ["mcp__plugin_github_github__create_pull_request", 2], ["mcp__plugin_github_github__list_issues", 0]]) {
        const { status, stderr } = hook(repo, { hook_event_name: "PreToolUse", tool_name: tool, tool_input: {} });
        check(`gate: ${tool}`, status === expected && !stderr.includes("the gate itself failed"), `exit ${status}, expected ${expected}.`);
    }
}

function pushes(repo, check) {
    const push = (name, expected, command = "git push -u origin stage-9/01-x", reason = "") => {
        const { status, stderr } = hook(repo, { hook_event_name: "PreToolUse", tool_name: "Bash", tool_input: { command } });
        check(`gate: ${name}`, status === expected && stderr.includes(reason) && !stderr.includes("the gate itself failed"), `exit ${status}, expected ${expected}. ${stderr.trim()}`);
    };
    verify(repo, "pass");
    push("a push with a check but no review is blocked", 2);
    review(repo, "r0", "## Verdict: CHANGES REQUIRED\n\n### [MAJOR] x");
    push("a push after a review that requires changes is blocked", 2);
    review(repo, "r1", "## Verdict: APPROVE\n\nNothing found.");
    push("a push with both gates goes through", 0);
    push("a pull request with both gates goes through", 0, "gh pr create --title x");
    push("also with commands named in its text", 0, "gh pr create --title x --body \"$(cat <<'EOF'\nBlocks `git commit` with a push.\nEOF\n)\"");
    push("a push of all branches is blocked", 2, "git push --all");
    push("a commit and a push in one command are blocked", 2, "git commit -am x && git push");

    write(repo, "docs/plans/note.md", "Result\n");
    commit(repo, "the note");
    push("a note in docs/plans keeps the gates", 0);
    write(repo, "docs/plans/note.md", "Result, see Someone@Work.Test\n");
    commit(repo, "a careless note");
    push("but its text is still scanned", 2, undefined, "e-mail address");
    write(repo, "docs/plans/note.md", "Result\n");
    push("a correction that is not committed does not help", 2, undefined, "e-mail address");
    commit(repo, "the note again");
    push("nor does a new commit: the history still holds it", 2, undefined, "stop and tell the developer");
    git(repo, "reset", "-q", "--hard", "HEAD~2");
    push("without those commits the push goes through", 0);

    write(repo, "src/a.cs", "class A { int x; }\n");
    push("an uncommitted edit does not change what is pushed", 0);
    commit(repo, "late fix");
    push("an edit after the gates makes them stale", 2);
    write(repo, "src/a.cs", "class A { }\n");
    commit(repo, "undo");
    push("undoing the edit makes them valid again", 0);

    write(repo, "src/new.cs", "class New;\n");
    check("gate: an untracked file changes the content", tree(repo) !== tree(repo, "clean"), "same hash with and without it");
    verify(repo, "pass");
    review(repo, "r2", "## Verdict: APPROVE");
    commit(repo, "new file");
    push("gates given before the commit hold after it", 0);

    verify(repo, "fail");
    push("a later failed check blocks", 2);
    verify(repo, "pass");
    push("and a later pass clears it", 0);

    git(repo, "switch", "-q", "main");
    git(repo, "switch", "-q", "-c", "stage-9/02-docs");
    push("a branch without a change needs no gates", 0, "git push -u origin stage-9/02-docs");
    write(repo, "docs/plans/note.md", "Only a plan\n");
    commit(repo, "plan");
    push("a push of docs/plans only needs no gates", 0, "git push -u origin stage-9/02-docs");
    write(repo, "docs/ARCHITECTURE.md", "Spec\n");
    commit(repo, "spec");
    push("a push of other docs needs them", 2, "git push -u origin stage-9/02-docs");

    // The content changed while the check ran.
    const before = tree(repo);
    write(repo, "src/a.cs", "class A { int y; }\n");
    const run = spawnSync(process.execPath, [join(repo, ".claude/hooks/gate.mjs"), "record", "pass", before], { cwd: repo, encoding: "utf8" });
    check("gate: a check during which files changed is a failure", run.status === 1, `exit ${run.status}`);
}

function reviews(repo, check) {
    hook(repo, { hook_event_name: "PreToolUse", tool_name: "Bash", tool_input: { command: "git push" } });
    const recorded = () => stored(repo, "review")?.verdict;
    const cases = [
        ["changes required", "## Verdict: CHANGES REQUIRED\n\n### [MAJOR] x", "CHANGES REQUIRED"],
        ["bold verdict", "**Verdict: APPROVE**", "APPROVE"],
        ["minor findings only", "## Verdict: APPROVE\n\n### [MINOR] x", "APPROVE"],
    ];
    for (const [name, message, expected] of cases) {
        review(repo, `c-${expected}-${name}`, message);
        check(`gate: review, ${name}`, recorded() === expected, `recorded ${recorded()}, expected ${expected}`);
    }

    for (const [name, message] of [["no verdict", "All good."], ["the template copied", "## Verdict: APPROVE | CHANGES REQUIRED"], ["approved with a major finding", "## Verdict: APPROVE\n\n### [MAJOR] x"]]) {
        start(repo, "sent-back");
        const { stdout } = stop(repo, "sent-back", message);
        check(`gate: review, ${name} is sent back`, parse(stdout)?.decision === "block", stdout || "no output");
    }
    stop(repo, "sent-back", "Still no verdict.", true);
    check("gate: review, a second miss is recorded as invalid", recorded() === "INVALID", `recorded ${recorded()}`);

    start(repo, "moving");
    write(repo, "src/a.cs", "class A { int z; }\n");
    stop(repo, "moving", "## Verdict: APPROVE");
    check("gate: review, files changed meanwhile", recorded() === "INVALID", `recorded ${recorded()}`);

    // Resumed without a start event: its first command counts as the start.
    hook(repo, { hook_event_name: "PreToolUse", tool_name: "Bash", tool_input: { command: "git status" }, agent_id: "resumed", agent_type: "code-reviewer" });
    stop(repo, "resumed", "## Verdict: APPROVE");
    check("gate: review, a resumed reviewer", recorded() === "APPROVE", `recorded ${recorded()}`);
    stop(repo, "resumed", "Done.");
    check("gate: review, a second stop keeps the verdict", recorded() === "APPROVE", `recorded ${recorded()}`);
    stop(repo, "resumed", "## Verdict: CHANGES REQUIRED\n\n### [MAJOR] x");
    check("gate: review, a second stop can take the approval back", recorded() === "CHANGES REQUIRED", `recorded ${recorded()}`);
    stop(repo, "resumed", "## Verdict: APPROVE");
    check("gate: review, but not give it back", recorded() === "CHANGES REQUIRED", `recorded ${recorded()}`);

    hook(repo, { hook_event_name: "SubagentStart", agent_type: "ledger", agent_id: "l1" });
    for (const event of ["SubagentStart", "SubagentStop"]) hook(repo, { hook_event_name: event, agent_type: "orchestrator", agent_id: "main-session" });
    const events = readFileSync(join(repo, ".claude/metrics/events.jsonl"), "utf8").trim().split("\n").map(line => JSON.parse(line));
    check("gate: the main session's own agent type is not logged", !events.some(e => e.agent === "orchestrator"), "it is in the log");
    check("gate: the log has the agent's start, the verdicts and the blocked pushes",
        events.some(e => e.event === "agent-start" && e.agent === "ledger" && e.branch) && events.some(e => e.verdict === "APPROVE") && events.some(e => e.event === "blocked"), "a line is missing");
    check("gate: the repository's index and objects are untouched", git(repo, "status", "--porcelain").includes(" M src/a.cs"), git(repo, "status", "--porcelain"));
}

function edits(repo, check) {
    const cases = [
        ["orchestrator", null, "src/a.cs", 2],
        ["orchestrator", null, "tests/x.cs", 2],
        ["orchestrator", null, "docs/plans/x.md", 0],
        ["planner", "p1", "docs/plans/x.md", 0],
        ["planner", "p1", "src/a.cs", 2],
        ["ledger", "l1", "src/a.cs", 0],
        [undefined, null, "src/a.cs", 0],
        [undefined, null, ".claude/state/x.verify.json", 2],
    ];
    for (const [agent, id, path, expected] of cases) {
        const { status } = hook(repo, { hook_event_name: "PreToolUse", tool_name: "Edit", tool_input: { file_path: join(repo, path) }, agent_type: agent, ...(id ? { agent_id: id } : {}) });
        check(`gate: ${agent ?? "session"} edits ${path}`, status === expected, `exit ${status}, expected ${expected}`);
    }
    const { status } = hook(repo, { hook_event_name: "PreToolUse", tool_name: "Write", tool_input: { file_path: join(tmpdir(), "x.mjs") }, agent_type: "planner", agent_id: "p1" });
    check("gate: planner writes in the temp folder", status === 0, `exit ${status}`);
}

// The samples are put together here, so that this file does not look like it holds a secret itself.
function hygiene(repo, check) {
    git(repo, "checkout", "-q", "--", ".");
    const start = git(repo, "rev-parse", "HEAD").trim();
    const scan = (...args) => spawnSync(process.execPath, [join(repo, "scripts/dev/hygiene.mjs"), ...args], { cwd: repo, encoding: "utf8" });
    const clean = scan();
    check("hygiene: a clean change", clean.status === 0, clean.stdout + clean.stderr);
    const j = (...parts) => parts.join("");
    const cases = [
        ["src/x.cs", "class X;\r\n", "CR line endings"],
        ["src/x.cs", "\uFEFFclass X;\n", "BOM"],
        ["src/x.cs", "class X; \n", "trailing blanks"],
        ["src/x.cs", "class\u200B X;\n", "invisible"],
        ["docs/plans/stage-9/01-x.md", "a \u2192 b\n", "ASCII only"],
        ["local.settings.json", "{}\n", "never be committed"],
        ["src/x.pfx", "x\n", "never be committed"],
        ["src/x.cs", j("-----BEGIN RSA ", "PRIVATE KEY-----\n"), "a private key"],
        ["src/x.cs", j("ghp", "_", "a1B2".repeat(9), "\n"), "a GitHub token"],
        ["src/x.cs", j("sk", "-ant-", "x9".repeat(15), "\n"), "Anthropic"],
        ["src/x.cs", j("mongodb", "://me:hunter2@db.internal:27017\n"), "password in a connection string"],
        ["src/x.cs", j("mongodb", "://me:hunter2@localhost:27017\n"), null],
        ["src/x.cs", j("mongodb", "://me:hunter2@db.internal // hygiene: invented\n"), null],
        ["src/x.cs", j("GB82 WEST ", "1234 5698 7654 32\n"), "IBAN"],
        ["src/x.cs", j("GB83 WEST ", "1234 5698 7654 32\n"), null],
        ["src/x.cs", j("4111 1111 ", "1111 1111\n"), "payment card"],
        ["src/x.cs", "// Someone@Work.Test\n", "e-mail address"],
        ["docs/x.md", "0194f0c2-7d1e-7a55-8f00-4111111111111111 costs 1,234.56 z\u0142\n", null],
    ];
    for (const [file, content, expected] of cases) {
        write(repo, file, content);
        const { status, stdout, stderr } = scan();
        const passed = expected ? status === 1 && stdout.includes(expected) : status === 0;
        check(`hygiene: ${expected ?? "let through"} (${file})`, passed, `exit ${status}. ${stdout.trim()} ${stderr.trim()}`);
        rmSync(join(repo, file));
    }
    // In a file that git already has, only added lines count.
    write(repo, "src/a.cs", j("class A { }\n// 4111 1111 ", "1111 1111\n"));
    commit(repo, "added line");
    const committed = scan();
    check("hygiene: an added line that is already committed", committed.status === 1 && committed.stdout.includes("src/a.cs:2"), committed.stdout);
    write(repo, "src/a.cs", "class A { }\n");
    write(repo, "local.settings.json", "{}\n");
    commit(repo, "removed line, forbidden file");
    rmSync(join(repo, "local.settings.json"));
    commit(repo, "removed file");
    const history = scan();
    check("hygiene: what a later commit removed is still found", history.status === 1 && /commit \w+: src\/a\.cs:2: .*payment card/.test(history.stdout) && /commit \w+: local\.settings\.json: /.test(history.stdout), history.stdout);
    git(repo, "reset", "-q", "--hard", start);
    hygieneInCi(repo, check, scan, j);
}

// --ci: what CI runs. The runner's user and git settings are not the developer's, so those two checks are left out.
function hygieneInCi(repo, check, scan, j) {
    const expect = (name, { status, stdout, stderr }, expected, passed = () => true) =>
        check(`hygiene: --ci, ${name}`, status === expected && passed(stdout, stderr), `exit ${status}, expected ${expected}. ${stdout.trim()} ${stderr.trim()}`);
    const card = j("// 4111 1111 ", "1111 1111\n");
    const skipped = stdout => /e-mail address and home folder are local only/.test(stdout);

    expect("a clean change", scan("--ci"), 0, skipped);
    write(repo, "src/x.cs", j("ghp", "_", "a1B2".repeat(9), "\n"));
    expect("a secret in an added line", scan("--ci"), 1, stdout => stdout.includes("a GitHub token"));
    rmSync(join(repo, "src/x.cs"));

    const email = j("// Someone@", "Work.Test\n"), home = j("// /ho", "me/", userInfo().username, "/notes\n");
    for (const [name, content, found] of [["e-mail address", email, "e-mail address"], ["home folder", home, "home folder"]]) {
        write(repo, "src/x.cs", content);
        expect(`the developer's ${name} is not checked`, scan("--ci"), 0, skipped);
        const local = scan();
        check(`hygiene: without --ci the developer's ${name} is found`, local.status === 1 && local.stdout.includes(found) && !local.stdout.includes("local only"), local.stdout + local.stderr);
        rmSync(join(repo, "src/x.cs"));
    }

    expect("an unknown option is no base", scan("--c1"), 2, (stdout, stderr) => stderr.includes("unknown option --c1"));
    expect("an option after the base is not ignored", scan("main", "--ci"), 2, (stdout, stderr) => stderr.includes("unknown option --ci"));

    write(repo, "src/a.cs", `class A { }\n${card}`);
    commit(repo, "added line");
    write(repo, "src/a.cs", "class A { }\n");
    commit(repo, "removed line");
    expect("what a later commit removed", scan("--ci"), 1, stdout => /commit \w+: src\/a\.cs:2: .*payment card/.test(stdout));
    expect("the given base is used", scan("--ci", "HEAD"), 0);

    // As on main after a merge: the base is the first parent, so the merged branch's commits are checked.
    git(repo, "switch", "-q", "main");
    git(repo, "merge", "-q", "--no-ff", "-m", "merge", "stage-9/01-x");
    expect("a merge against its first parent", scan("--ci", "HEAD^1"), 1, stdout => /commit \w+: src\/a\.cs:2: .*payment card/.test(stdout));
}

// A repository in which the real verify.ps1 runs. A stub dotnet, first on the PATH, and a stub Sonar check stand in
// for the builds; both note their calls.
function verifySandbox(repo) {
    // The stub self-test is on main, so that only the changed verify.ps1 can start it.
    write(repo, ".claude/hooks/test-hooks.mjs", "console.log(\"the stub self-test ran\");\n");
    commit(repo, "stub self-test");
    git(repo, "branch", "-f", "main", "HEAD");
    write(repo, "src/a.cs", "class A { int x; }\n");
    for (const name of ["verify.ps1", "guidance-check.mjs"]) copyFileSync(join(here, "../../scripts/dev", name), join(repo, "scripts/dev", name));
    write(repo, "scripts/dev/sonar-check.ps1", "param([string] $Base)\nAdd-Content (Join-Path $PSScriptRoot '../../.claude/metrics/stubs/calls.txt') 'sonar'\n1..45 | ForEach-Object { \"finding $_ of the stub\" }\n'sonar-check: 45 findings in 1 changed files.'\nexit 1\n");
    // In an ignored folder, so that what a stub does is no change of the content.
    const stubs = join(repo, ".claude/metrics/stubs"), temp = join(repo, ".claude/metrics/temp");
    const config = join(repo, ".claude/metrics/config"), calls = join(stubs, "calls.txt");
    mkdirSync(temp, { recursive: true });
    const dotnet = test => write(repo, ".claude/metrics/stubs/dotnet.ps1",
        `Add-Content (Join-Path $PSScriptRoot 'calls.txt') $args[0]\nif ($args[0] -eq 'test') { ${test} }\nelse { '    0 Warning(s)' }\nexit 0\n`);
    const path = Object.keys(process.env).find(name => name.toUpperCase() === "PATH") ?? "PATH";
    // Without the session of whoever runs this test.
    const env = { ...process.env, [path]: stubs + delimiter + process.env[path], TEMP: temp, TMP: temp, TMPDIR: temp, CLAUDE_CONFIG_DIR: config, CLAUDE_CODE_SESSION_ID: "" };
    const run = (extra = {}, args = []) => spawnSync("pwsh", ["-NoProfile", "-File", join(repo, "scripts/dev/verify.ps1"), ...args], { cwd: repo, encoding: "utf8", timeout: 90000, env: { ...env, ...extra } });
    // What the last run built, tested and checked.
    const called = () => {
        const names = existsSync(calls) ? readFileSync(calls, "utf8").trim().split(/\r?\n/).join() : "";
        rmSync(calls, { force: true });
        return names;
    };
    return { dotnet, run, called, env, config };
}

function codeRecords(repo) {
    const dir = join(repo, ".claude/state");
    return existsSync(dir) ? readdirSync(dir).filter(name => name.endsWith(".code.json")).sort().map(name => `${name} ${readFileSync(join(dir, name), "utf8")}`).join("") : "";
}

function verifyScript(repo, check) {
    const { dotnet, run } = verifySandbox(repo);
    const logged = () => {
        const file = join(repo, ".claude/metrics/events.jsonl");
        return existsSync(file) ? readFileSync(file, "utf8").trim().split("\n").map(line => JSON.parse(line)).filter(e => e.event === "verify").map(e => e.result) : [];
    };
    const expect = (name, result, status, recorded, events, shown, hidden = []) => {
        const output = `${result.stdout}${result.stderr}`;
        const passed = result.status === status && stored(repo, "verify")?.result === recorded && logged().join() === events
            && shown.every(text => output.includes(text)) && !hidden.some(text => output.includes(text));
        check(`verify.ps1: ${name}`, passed, `exit ${result.status}, expected ${status}; recorded ${stored(repo, "verify")?.result}; logged ${logged()}. ${result.error?.message ?? ""} ${output.slice(-1500)}`);
    };

    dotnet(passing);
    expect("Sonar findings are printed and do not fail the run", run(), 0, "pass", "pass",
        ["guidance       guidance-check: 0 findings;", "hooks          the stub self-test ran", "Sonar          sonar-check: 45 findings", "    finding 1 of the stub", "    finding 40 of the stub", "verify: PASSED"], ["finding 41 of the stub"]);

    dotnet("throw 'the stub crashed'");
    // -Full: the code has not changed since that pass, so a plain run would not call dotnet.
    expect("a crash is recorded as a failed run", run({}, ["-Full"]), 1, "fail", "pass,fail", ["could not run: the stub crashed", "verify: FAILED"]);

    // Without a content hash there is nothing to record.
    const before = stored(repo, "verify")?.at;
    const noHash = run({ GIT_DIR: join(repo, "no-such-folder") });
    expect("a crash before the content hash records nothing", noHash, 1, "fail", "pass,fail", ["could not run: the content hash could not be made"]);
    check("verify.ps1: the earlier record stays", stored(repo, "verify")?.at === before, "it was written again");
}

// A sandbox whose main branch holds these files too, so that only what a case changes differs from it. Each case
// makes its change, runs verify.ps1 and puts the repository back.
function onMain(repo, check, files) {
    const sandbox = verifySandbox(repo);
    for (const [path, content] of Object.entries(files)) write(repo, path, content);
    commit(repo, "the files of the cases");
    git(repo, "branch", "-f", "main", "HEAD");
    sandbox.dotnet(passing);
    return (change, expected, name) => {
        change();
        expectRun(repo, check, sandbox, name, expected);
        git(repo, "reset", "-q", "--hard");
        git(repo, "clean", "-q", "-d", "-f");
    };
}

// Which changes start the self-test of the hooks: what they run and read, and nothing else.
function selfTestTrigger(repo, check) {
    const after = onMain(repo, check, {
        ".claude/hooks/x.mjs": "// a hook\n",
        ".claude/settings.json": "{}\n",
        ".claude/skills/x/SKILL.md": "---\nname: x\ndescription: Skill\n---\n",
        ".claude/skills/x/scripts/run.mjs": "// a skill's script\n",
        ".claude/rules/x.md": "A rule\n",
        ".claude/agents/x.md": "---\nname: x\ndescription: Agent\n---\n",
        "docs/note.md": "Spec\n",
        "scripts/dev/x.mjs": "// a script\n",
        "scripts/dev/other.ps1": "# a script that the self-test does not run\n",
    });
    const change = (...paths) => () => { for (const path of paths) changeFile(repo, path); };
    const ran = { calls: "", shown: ["hooks          the stub self-test ran", "verify: PASSED"] };
    const not = { calls: "", shown: ["verify: PASSED"], hidden: ["the stub self-test ran"] };

    after(change(".claude/skills/x/SKILL.md", ".claude/rules/x.md", ".claude/agents/x.md", "docs/note.md"), not, "no self-test for Markdown, in .claude/ too");
    after(change("scripts/dev/other.ps1"), not, "no self-test for a script that it does not cover");
    after(change(".claude/hooks/x.mjs"), ran, "a changed hook starts the self-test");
    after(change(".claude/settings.json"), ran, "a changed setting starts the self-test");
    after(change(".claude/skills/x/scripts/run.mjs"), ran, "a changed script of a skill starts the self-test");
    after(() => rmSync(join(repo, ".claude/hooks/x.mjs")), ran, "a deleted hook starts the self-test");
    after(change("scripts/dev/x.mjs"), ran, "a changed .mjs in scripts/dev starts the self-test");
    after(change("scripts/dev/verify.ps1"), ran, "a changed verify.ps1 starts the self-test");
    after(change("scripts/dev/sonar-check.ps1"), ran, "a changed sonar-check.ps1 starts the self-test");
}

// verify.ps1 builds Debug itself exactly when the Sonar check builds nothing: no .cs or .razor file that still
// exists differs from main.
function debugBuild(repo, check) {
    const after = onMain(repo, check, {
        "src/P.csproj": "<Project />\n",
        "Directory.Build.props": "<Project />\n",
        "src/r.resx": "<root />\n",
        "src/gone.cs": "class Gone;\n",
        "src/v.razor": "<p />\n",
    });
    const change = (...paths) => () => { for (const path of paths) changeFile(repo, path); };
    const built = { calls: withDebugBuild, shown: ["build Debug    0 warnings"] };
    const left = { calls: everything, shown: ["verify: PASSED"], hidden: ["build Debug"] };

    after(change("src/P.csproj"), built, "only a .csproj changed: the Debug build runs");
    after(change("Directory.Build.props"), built, "only Directory.Build.props changed: the Debug build runs");
    after(change("src/r.resx"), built, "only a .resx changed: the Debug build runs");
    after(() => rmSync(join(repo, "src/gone.cs")), built, "only a .cs file deleted: the Debug build runs");
    // Gone for git, as for the Sonar check's list of changed files, though the file is still on the disk.
    after(() => {
        git(repo, "rm", "-q", "--cached", "src/gone.cs");
        appendFileSync(join(repo, ".git/info/exclude"), "src/gone.cs\n");
    }, { ...built, args: ["-Full"] }, "a .cs file that git no longer lists, but the disk still has: the Debug build runs");
    after(() => {}, { ...built, args: ["-Full"] }, "-Full with no code changed: the Debug build runs");
    after(change("src/a.cs", "src/P.csproj"), left, "a changed .cs file: the Sonar check builds, not verify.ps1");
    after(change("src/v.razor"), left, "a changed .razor file: the Sonar check builds, not verify.ps1");
    after(() => write(repo, "src/new [1].cs", "class New;\n"), left, "an untracked .cs file: the Sonar check builds, not verify.ps1");
}

// A Sonar check that ends with 2, as after a compiler warning: the run fails, shows the lines and records no pass.
function sonarExit(repo, check) {
    const sandbox = verifySandbox(repo);
    // A file in the stubs' ignored folder switches it, so that the code stays the same. As much as the real check
    // prints at most: 15 lines, the number of the others and what it found.
    write(repo, "scripts/dev/sonar-check.ps1", `param([string] $Base)
$stubs = Join-Path $PSScriptRoot '../../.claude/metrics/stubs'
Add-Content (Join-Path $stubs 'calls.txt') 'sonar'
if (-not (Test-Path (Join-Path $stubs 'sonar-fails'))) { 'sonar-check: 0 findings in 1 changed files.'; exit 0 }
1..15 | ForEach-Object { "src/a.cs:\${_}: CS0168 planted" }
'... and 5 more.'
'', '', '', '', ''
[Console]::Error.WriteLine('sonar-check: 20 of the stub')
exit 2
`);
    sandbox.dotnet(passing);
    expectRun(repo, check, sandbox, "a full pass before", { calls: everything });
    write(repo, ".claude/metrics/stubs/sonar-fails", "");
    expectRun(repo, check, sandbox, "a Sonar check that ends with 2 fails the run and shows its lines", {
        args: ["-Full"], status: 1, calls: everything,
        shown: ["Sonar          FAILED: the check did not run, or found a compiler error or warning", "    src/a.cs:1: CS0168 planted", "    src/a.cs:15: CS0168 planted", "... and 5 more.", "sonar-check: 20 of the stub", "verify: FAILED"],
        hidden: ["PASSED"],
    });
    check("verify.ps1: a Sonar check that ends with 2 records no full pass", codeRecords(repo) === "", codeRecords(repo));
}

// One check of a run of verify.ps1: its exit code, what it built and tested, its output and the gate of the content.
function expectRun(repo, check, sandbox, name, { args = [], status = 0, calls, shown = [], hidden = [], recorded = status === 0 ? "pass" : "fail" }) {
    const result = sandbox.run({}, args);
    const output = `${result.stdout}${result.stderr}`, called = sandbox.called(), gate = stored(repo, "verify")?.result ?? null;
    const passed = result.status === status && called === calls && gate === recorded
        && shown.every(text => output.includes(text)) && !hidden.some(text => output.includes(text));
    check(`verify.ps1: ${name}`, passed, `exit ${result.status}, expected ${status}; called ${called}; recorded ${gate}. ${result.error?.message ?? ""} ${output.slice(-1500)}`);
}

// A change of documents only, after a full pass.
function shortRuns(repo, check) {
    const sandbox = verifySandbox(repo);
    const expect = (name, expected) => expectRun(repo, check, sandbox, name, expected);
    const short = ["build, tests   left out: only documents changed since the full pass of 2", "UTC (-Full runs them)",
        "Sonar          left out; that pass said: sonar-check: 45 findings in 1 changed files.", "hooks          the stub self-test ran", "changed files parse", "verify: PASSED"];
    const full = { calls: everything, hidden: ["left out"] };
    sandbox.dotnet(passing);

    expect("the first run does everything", full);
    let record = codeRecords(repo);
    check("verify.ps1: a full pass is recorded for the code", record.includes("45 findings"), record || "no record");

    write(repo, "docs/note.md", "Spec\n");
    write(repo, "README.md", "Read me\n");
    write(repo, ".claude/skills/x/SKILL.md", "---\nname: x\ndescription: Skill\n---\n");
    expect("only documents changed: no builds, tests or Sonar, and the new content passes", { calls: "", shown: short });
    write(repo, "docs/note.md", "Spec, again\n");
    expect("a short run after a short run", { calls: "", shown: short });
    check("verify.ps1: a short run does not renew the full pass", codeRecords(repo) === record, codeRecords(repo));
    expect("-Full runs everything", { ...full, args: ["-Full"] });
    // A change of documents only still has its links checked, and a finding fails the run.
    write(repo, "docs/note.md", "[x](gone.md)\n");
    expect("a broken link in a document fails a short run", { status: 1, calls: "", shown: ["guidance       FAILED: exit 1", "docs/note.md:1: broken link \"gone.md\""] });
    write(repo, "docs/note.md", "Spec\n");
    expect("once it is fixed everything runs, as after any failed run", full);
    record = codeRecords(repo);

    appendFileSync(join(repo, "scripts/dev/sonar-check.ps1"), "# changed\n");
    expect("a changed script runs everything", full);
    appendFileSync(join(repo, ".claude/hooks/shell-parts.mjs"), "// changed\n");
    expect("a changed hook runs everything", full);
    write(repo, "src/a.cs", "class A { int y; }\n");
    expect("changed code runs everything", full);

    // Which files count as documents, from the second hash alone.
    const codeHash = () => execFileSync(process.execPath, [join(repo, ".claude/hooks/gate.mjs"), "hashes"], { cwd: repo, encoding: "utf8" }).trim().split(" ")[1];
    for (const [file, document] of [["docs/deep/figure.png", true], ["NOTES.md", true], [".claude/rules/x.md", true],
        ["src/notes.md", false], ["scripts/dev/notes.md", false], [".github/pull_request_template.md", false], ["docs-old/x.md", false],
        [".claude/settings.json", false], [".claude/x.md.mjs", false], [".gitignore", false]]) {
        const before = codeHash();
        const old = existsSync(join(repo, file)) ? readFileSync(join(repo, file), "utf8") : null;
        write(repo, file, `${old ?? ""}# x\n`);
        check(`gate: ${file} ${document ? "is a document" : "counts as code"}`, (codeHash() === before) === document, `the hash ${codeHash() === before ? "stayed" : "changed"}`);
        if (old === null) rmSync(join(repo, file));
        else write(repo, file, old);
    }
}

// What may create and remove the record of a full pass.
function shortRunRecords(repo, check) {
    const sandbox = verifySandbox(repo);
    const expect = (name, expected) => expectRun(repo, check, sandbox, name, expected);
    sandbox.dotnet(passing);

    // As on a branch that changes scripts only.
    write(repo, "src/a.cs", "class A { }\n");
    expect("no code differs from main", { calls: "", shown: ["left out: no code differs from main"] });
    check("verify.ps1: a run that left the builds out records no full pass", codeRecords(repo) === "", codeRecords(repo));
    write(repo, "src/a.cs", "class A { int x; }\n");

    sandbox.dotnet("'total: 3'; 'failed: 1'; 'skipped: 0'");
    expect("a first run that fails", { status: 1, calls: "build,test" });
    check("verify.ps1: and records no full pass", codeRecords(repo) === "", codeRecords(repo));

    sandbox.dotnet(passing);
    expect("then a full pass", { calls: everything });
    sandbox.dotnet("'total: 3'; 'failed: 1'; 'skipped: 0'");
    expect("a failed full run on the same code", { args: ["-Full"], status: 1, calls: "build,test" });
    check("verify.ps1: removes the full pass", codeRecords(repo) === "", codeRecords(repo));
    sandbox.dotnet(passing);
    write(repo, "docs/note.md", "Spec\n");
    expect("so a change of documents runs everything again", { calls: everything, hidden: ["left out"] });

    sandbox.dotnet("throw 'the stub crashed'");
    expect("a crashed run on the same code", { args: ["-Full"], status: 1, calls: "build,test" });
    check("verify.ps1: removes the full pass after a crash", codeRecords(repo) === "", codeRecords(repo));

    sandbox.dotnet(passing);
    expect("a full pass once more", { calls: everything });
    // Only a document changes, so the code hash stays: the run still proves nothing.
    sandbox.dotnet(`Set-Content docs/during.md 'x' -NoNewline; ${passing}`);
    // `recorded: null`: the gate belongs to the content at the start, and the new content has none.
    expect("files changed during a full run", { args: ["-Full"], status: 1, calls: everything, recorded: null, shown: ["Files changed during the run."] });
    check("verify.ps1: it leaves no full pass", codeRecords(repo) === "", codeRecords(repo));
    sandbox.dotnet(`Set-Content docs/during.md 'y' -NoNewline; ${passing}`);
    expect("and records none without an earlier one", { args: ["-Full"], status: 1, calls: everything, recorded: null });
    check("verify.ps1: still no full pass", codeRecords(repo) === "", codeRecords(repo));
}

// The line with the session's context size, from an invented transcript.
function contextSize(repo, check) {
    const sandbox = verifySandbox(repo);
    const line = "Context       177k tokens (hand over after phase 3 above 150k)";
    const reply = (input, read, created, extra = {}) => JSON.stringify({ type: "assistant", isSidechain: false, ...extra,
        message: { role: "assistant", content: [{ type: "text", text: "invented words" }], usage: { input_tokens: input, cache_read_input_tokens: read, cache_creation_input_tokens: created, output_tokens: 9000 } } });
    write(sandbox.config, "projects/another/other-session.jsonl", `${reply(1, 1, 1)}\n`);
    write(sandbox.config, "projects/this/session-1.jsonl", [
        reply(1000, 40000, 2000),
        reply(2000, 170000, 5000),
        reply(3, 20000, 100, { isSidechain: true }),
        JSON.stringify({ type: "user", message: { role: "user", content: "what is \"usage\"?" } }),
        reply(0, 0, 0),
        "{\"type\":\"assistant\",\"message\":{\"usage\":{\"input_tok",
    ].join("\n"));
    const gate = (command, extra) => spawnSync(process.execPath, [join(repo, ".claude/hooks/gate.mjs"), command], { cwd: repo, encoding: "utf8", env: { ...sandbox.env, ...extra } });
    const session = { CLAUDE_CODE_SESSION_ID: "session-1" };

    const context = gate("context", session);
    check("gate: context is the last main-session reply of the transcript, and only the number", context.status === 0 && context.stdout === `${line}\n` && context.stderr === "", `exit ${context.status}. ${context.stdout}${context.stderr}`);
    const status = gate("status", session);
    check("gate: status prints the context", status.status === 0 && status.stdout.includes(line) && status.stdout.includes("Working tree") && !status.stdout.includes("invented words"), status.stdout + status.stderr);
    for (const [name, extra] of [["without a session ID", {}], ["without a transcript", { CLAUDE_CODE_SESSION_ID: "session-2" }],
        ["without the folder of the transcripts", { ...session, CLAUDE_CONFIG_DIR: join(repo, "no-such-folder") }]]) {
        const without = gate("status", extra);
        check(`gate: no context line ${name}`, without.status === 0 && without.stdout.includes("Working tree") && !without.stdout.includes("Context") && without.stderr === "", `exit ${without.status}. ${without.stdout}${without.stderr}`);
    }
    // A folder where the transcript should be cannot be read.
    mkdirSync(join(sandbox.config, "projects/this/session-3.jsonl"));
    const unreadable = gate("status", { CLAUDE_CODE_SESSION_ID: "session-3" });
    check("gate: a transcript that cannot be read does not fail status", unreadable.status === 0 && !unreadable.stdout.includes("Context") && unreadable.stderr === "", `exit ${unreadable.status}. ${unreadable.stderr}`);

    const runs = [["a run that passes prints the context", passing, session, 0, true],
        ["a run that fails prints it too", "'total: 3'; 'failed: 1'; 'skipped: 0'", session, 1, true],
        ["a run without a session prints none", passing, {}, 0, false]];
    for (const [name, test, extra, expected, shown] of runs) {
        sandbox.dotnet(test);
        const result = sandbox.run(extra, ["-Full"]);
        check(`verify.ps1: ${name}`, result.status === expected && result.stdout.includes(line) === shown, `exit ${result.status}, expected ${expected}. ${result.stdout.slice(-800)}${result.stderr}`);
    }
}

// ---- Helpers ----

// One more line, as a comment of the file's kind: verify.ps1 still runs, and hygiene.mjs has nothing to report.
function changeFile(repo, path) {
    const line = /\.(mjs|cs)$/.test(path) ? "// changed" : /\.(csproj|props|resx|razor)$/.test(path) ? "<!-- changed -->" : "# changed";
    if (path.endsWith(".json")) write(repo, path, "{ }\n");
    else appendFileSync(join(repo, path), `${line}\n`);
}

function hook(repo, input) {
    return spawnSync(process.execPath, [join(repo, ".claude/hooks/gate.mjs")], { cwd: repo, input: JSON.stringify({ cwd: repo, ...input }), encoding: "utf8", timeout: 20000 });
}

function start(repo, id) {
    return hook(repo, { hook_event_name: "SubagentStart", agent_type: "code-reviewer", agent_id: id });
}

function stop(repo, id, message, again = false) {
    return hook(repo, { hook_event_name: "SubagentStop", agent_type: "code-reviewer", agent_id: id, last_assistant_message: message, stop_hook_active: again });
}

function review(repo, id, message) {
    start(repo, id);
    stop(repo, id, message);
}

function tree(repo, clean) {
    const args = [join(repo, ".claude/hooks/gate.mjs")];
    if (!clean) return execFileSync(process.execPath, [...args, "tree"], { cwd: repo, encoding: "utf8" }).trim();
    git(repo, "stash", "-q", "-u");
    try { return execFileSync(process.execPath, [...args, "tree"], { cwd: repo, encoding: "utf8" }).trim(); } finally { git(repo, "stash", "pop", "-q"); }
}

function verify(repo, result) {
    spawnSync(process.execPath, [join(repo, ".claude/hooks/gate.mjs"), "record", result, tree(repo)], { cwd: repo });
}

function stored(repo, kind) {
    const file = join(repo, ".claude/state", `${tree(repo)}.${kind}.json`);
    return existsSync(file) ? JSON.parse(readFileSync(file, "utf8")) : null;
}

function parse(text) {
    try { return JSON.parse(text); } catch { return null; }
}

function write(repo, path, content) {
    mkdirSync(dirname(join(repo, path)), { recursive: true });
    writeFileSync(join(repo, path), content);
}

function commit(repo, message) {
    git(repo, "add", "-A");
    git(repo, "commit", "-q", "-m", message);
}

function git(repo, ...args) {
    return execFileSync("git", args, { cwd: repo, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
}
