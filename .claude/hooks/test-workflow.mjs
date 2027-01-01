// Self-test of scripts/dev/step-context.mjs and scripts/dev/workflow-report.mjs: two sections of test-gate.mjs,
// which gives each a throwaway repository. A script stands in for GitHub's gh; nothing reaches the network.

import { execFileSync, spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const scripts = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "scripts", "dev");

export function stepContext(repo, check) {
    copyFileSync(join(scripts, "step-context.mjs"), join(repo, "scripts/dev/step-context.mjs"));
    git(repo, "switch", "-q", "main");
    write(repo, "CLAUDE.md", "Plan index: `docs/plans/stage-9-plan.md` (approved).\n");
    const table = (...statuses) => `# Plan\n\n## Rules for every step\n\n- The rule.\n\n## Steps\n\n| # | Step | Cx | Agent | Depends on | Status |\n|---|---|---|---|---|---|\n${
        [["1", "01-a", "approval"], ["2", "02-b", "1"], ["2b", "02b-c", "1 to 2"], ["3", "03-d", "all"], ["4", "04-e", "1 to 3"]]
            .map(([n, name, on], i) => `| ${n} | [Step ${name}](stage-9/${name}.md) | M | \`ledger\` on Opus, then \`tester\` | ${on} | ${statuses[i] ?? "todo"} |`).join("\n")}\n\n## Phase 9 is complete when\n`;
    write(repo, "docs/plans/stage-9-plan.md", table("done", "done", "todo", "todo"));
    for (const name of ["01-a", "02-b", "02b-c", "03-d", "04-e"]) {
        write(repo, `docs/plans/stage-9/${name}.md`, `# Step ${name}\n\nBranch: \`stage-9/${name}\`. Decisions: [C2](decisions.md#c2).\nAlso C1.\n`);
    }
    write(repo, "docs/plans/stage-9/decisions.md", "# Decisions\n\n<a id=\"c1\"></a>\n\n## C1. One\n\nFirst text.\n\n<a id=\"c2\"></a>\n\n## C2. Two\n\nSecond text.\n\n## Packages\n\nNone.\n");
    write(repo, ".gitignore", ".claude/state/\n.claude/metrics/\norigin.git/\ngh.mjs\ngh.json\n");
    commit(repo, "plan");
    git(repo, "init", "-q", "--bare", "origin.git");
    git(repo, "remote", "add", "origin", join(repo, "origin.git"));
    git(repo, "push", "-q", "origin", "main");
    write(repo, "gh.mjs", "import { readFileSync } from \"node:fs\";\nconst [group, , ...rest] = process.argv.slice(2), value = name => rest[rest.indexOf(name) + 1];\nif (group === \"pr\" && !rest.includes(\"open\") && value(\"--head\") !== \"stage-9/02-b\") process.exit(1);\nif (group === \"run\" && rest.includes(\"--limit\") && ![process.env.TEST_MAIN, \"abcdef1234567890\"].includes(value(\"--commit\"))) process.exit(1);\nconst answer = JSON.parse(readFileSync(new URL(\"gh.json\", import.meta.url)))[process.argv.slice(2, 4).join(\" \") + (process.argv.includes(\"open\") ? \" open\" : \"\")];\nif (answer === undefined) process.exit(1);\nconsole.log(typeof answer === \"string\" ? answer : JSON.stringify(answer));\n");
    const green = {
        "pr list": [{ number: 7, state: "MERGED", mergeCommit: { oid: "abcdef1234567890" }, statusCheckRollup: [{ conclusion: "SUCCESS" }, { conclusion: "SKIPPED" }] }], "pr list open": [],
        "run list": [{ databaseId: 1, status: "completed", conclusion: "success" }], "run view": "Build and test\tTest\ttotal: 12\nBuild and test\tTest\tskipped: 3\nEnd-to-end tests\tPublish and test\ttotal: 5\nEnd-to-end tests\tPublish and test\tskipped: 0\n",
    };
    const run = (name, args, expected, shown = [], hidden = [], answers = green) => {
        write(repo, "gh.json", JSON.stringify(answers));
        const { status, stdout, stderr } = spawnSync(process.execPath, [join(repo, "scripts/dev/step-context.mjs"), ...args], { cwd: repo, encoding: "utf8", env: { ...process.env, FINTRACK_GH_SCRIPT: join(repo, "gh.mjs"), TEST_MAIN: git(repo, "rev-parse", "origin/main").trim() } });
        const missing = shown.filter(text => !(stdout + stderr).includes(text)), extra = hidden.filter(text => stdout.includes(text));
        check(`step-context: ${name}`, status === expected && missing.length === 0 && extra.length === 0, `exit ${status}, expected ${expected}; missing: ${missing.join(" | ")}; unwanted: ${extra.join(" | ")}. ${stdout.slice(0, 900)} ${stderr.trim()}`);
    };

    run("a step that may begin", ["2b"], 0,
        ["Ready. Next: git switch -c stage-9/02b-c", "Agent: `ledger` on Opus, then `tester`", "Second text.", "Named without a link", "- The rule.", "Merged as PR #7 (`abcdef1`); CI green on the pull request and on `main`", "(12 tests, 3 explicit skipped)"],
        ["First text.", "Packages", "FAIL", "- ?", "Token usage", "token-usage"]);
    run("dependencies that are not done", ["3"], 1, ["not done yet: 2b"], ["Second text."]);
    run("a step that is done", ["2"], 1, ["the step's status is \"done\""]);
    run("a range with steps that are not done", ["4"], 1, ["not done yet: 2b, 3"]);
    run("a step that does not exist", ["5"], 2, ["has no step 5"]);
    run("a stage that does not exist", ["2b", "--stage", "8"], 2, ["no stage \"8\""]);
    run("the previous pull request is open", ["2b"], 1, ["PR #7 of step 2 is OPEN"], [], { ...green, "pr list": [{ number: 7, state: "OPEN" }] });
    run("the previous step has no pull request", ["2b"], 1, ["has no pull request from stage-9/02-b"], [], { ...green, "pr list": [] });
    run("the previous pull request had a failed check", ["2b"], 0, ["CI not all green on the pull request, green on `main`"], [],
        { ...green, "pr list": [{ ...green["pr list"][0], statusCheckRollup: [{ conclusion: "SUCCESS" }, { conclusion: "FAILURE" }] }] });
    run("CI failed on main", ["2b"], 1, ["is failure"], [], { ...green, "run list": [{ databaseId: 1, status: "completed", conclusion: "failure" }] });
    run("CI still runs on main", ["2b"], 1, ["is in_progress"], [], { ...green, "run list": [{ databaseId: 1, status: "in_progress", conclusion: "" }] });
    run("CI never ran on main", ["2b"], 1, ["CI has not run on main"], [], { ...green, "run list": [] });
    run("GitHub does not answer", ["2b"], 0, ["Ready, but 2 could not be checked", "write it by hand"], [], {});
    run("another open pull request is named, Dependabot's is not", ["2b"], 0, ["PR #8 is still open: Mine"], ["PR #9"],
        { ...green, "pr list open": [{ number: 8, title: "Mine", author: { is_bot: false } }, { number: 9, title: "Bump", author: { is_bot: true } }] });

    write(repo, "src/a.cs", "class A { int q; }\n");
    run("changes that are not committed", ["2b"], 1, ["not committed"]);
    commit(repo, "ahead");
    run("main is not what GitHub has", ["2b"], 1, ["main differs from origin/main"]);
    git(repo, "push", "-q", "origin", "main");
    git(repo, "remote", "set-url", "origin", join(repo, "gone.git"));
    run("the remote does not answer", ["2b"], 0, ["?    main is what GitHub has: could not be checked"]);
    git(repo, "remote", "set-url", "origin", join(repo, "origin.git"));

    git(repo, "switch", "-q", "-c", "stage-9/02b-c");
    write(repo, "src/a.cs", "class A { int w; }\n");
    run("the step has begun", ["2b"], 0, ["checked out: the step has begun", "Second text."], ["The previous step", "git switch -c"]);
    commit(repo, "work");
    git(repo, "switch", "-q", "main");
    run("its branch exists already", ["2b"], 1, ["the branch exists already (stage-9/02b-c)"]);
    git(repo, "branch", "-q", "-D", "stage-9/02b-c");
    git(repo, "switch", "-q", "-c", "other");
    run("on another branch", ["2b"], 1, ["on \"other\""]);

    git(repo, "switch", "-q", "main");
    write(repo, "docs/plans/stage-9-plan.md", table("done", "done", "blocked", "todo"));
    write(repo, "docs/plans/stage-9/02-b.md", "# Step\n\n- *Merged as PR #7*\n");
    commit(repo, "blocked");
    git(repo, "push", "-q", "origin", "main");
    run("a blocked step", ["2b"], 1, ["the step is blocked"]);
    write(repo, "docs/plans/stage-9-plan.md", table("done", "done", "todo", "todo"));
    commit(repo, "recorded");
    git(repo, "push", "-q", "origin", "main");
    run("a previous step that is recorded", ["2b"], 0, ["02-b.md has it"], ["Token usage"]);
}

export function workflowReport(repo, check) {
    copyFileSync(join(scripts, "workflow-report.mjs"), join(repo, "scripts/dev/workflow-report.mjs"));
    const at = minute => `2030-01-01T10:${String(minute).padStart(2, "0")}:00.000Z`;
    const event = (minute, name, rest = {}) => ({ at: at(minute), branch: "stage-9/01-x", event: name, ...rest });
    const reviewer = { agent: "code-reviewer", id: "r1" };
    const log = (name, entries) => write(repo, `.claude/metrics/${name}`, entries.map(entry => JSON.stringify(entry)).join("\n") + "\n{\"cut");
    const run = (name, expected, shown, hidden = [], branch = ["stage-9/01-x"]) => {
        const { status, stdout, stderr } = spawnSync(process.execPath, [join(repo, "scripts/dev/workflow-report.mjs"), ...branch], { cwd: repo, encoding: "utf8" });
        const missing = shown.filter(text => !(stdout + stderr).includes(text)), extra = hidden.filter(text => stdout.includes(text));
        check(`workflow-report: ${name}`, status === expected && missing.length === 0 && extra.length === 0, `exit ${status}, expected ${expected}; missing: ${missing.join(" | ")}; unwanted: ${extra.join(" | ")}. ${stdout} ${stderr.trim()}`);
    };
    rmSync(join(repo, ".claude/metrics"), { recursive: true, force: true });
    run("no log", 1, ["The log has: nothing"]);

    log("events.jsonl", [
        event(0, "agent-start", { agent: "ledger", id: "l1" }), event(5, "agent-stop", { agent: "ledger", id: "l1" }),
        event(6, "agent-stop", { agent: "", id: "helper" }), event(7, "agent-stop", { agent: "orchestrator", id: "main-session" }),
        event(8, "verify", { tree: "a".repeat(40), result: "fail", changed: true }), event(12, "verify", { tree: "b".repeat(40), result: "pass", changed: false }),
        event(13, "agent-start", reviewer), event(15, "agent-stop", { ...reviewer, verdict: "CHANGES REQUIRED", note: "" }),
        event(16, "blocked", { ref: "HEAD", tree: "b".repeat(40), missing: ["not reviewed"] }),
        event(20, "agent-start", reviewer), event(21, "agent-stop", { ...reviewer, verdict: "APPROVE", note: "" }),
        // Logged under the old name and stopped under the new one: one run of one agent.
        event(30, "agent-start", { agent: "test-writer", id: "t2" }), event(33, "agent-stop", { agent: "tester", id: "t2" }),
        event(40, "agent-start", { agent: "tester", id: "t1" }),
        { ...event(22, "blocked", { missing: ["another branch"] }), branch: "other" },
    ]);
    run("no session logged yet", 0, ["14 of 14 events belong to no logged session"], ["| Session |"]);

    const agent = (name, cacheRead, agentCtx = null) => ({ agent: name, model: "m", turns: 2, firstCtx: 20000, agentCtx, peakCtx: 90000, input: 1, cacheWrite: 1, cacheRead, output: 1000 });
    const session = (id, from, to, agents) => ({ session: id, from: at(from), to: at(to), agents });
    log("sessions.jsonl", [
        session("aaaaaaaa-1", 0, 10, [agent("main", 999000000)]), // resumed: the next line replaces it
        session("aaaaaaaa-1", 0, 30, [agent("main", 3000000, 50000), agent("ledger (slice 1)", 1000000)]),
        session("bbbbbbbb-2", 50, 55, [agent("main", 7000000)]),
        session("cccccccc-3", 30, 33, [agent("test-writer (old run)", 0), agent("test-writer", 0), agent("tester", 0)]),
    ]);
    run("a whole run", 0, [
        "first to last event: 40 min", "| ledger `l1` | 1 | 5 min | - |", "| code-reviewer `r1` | 2 | 1 min | APPROVE |", "| tester `t1` | 1 | no end logged | - |", "| tester `t2` | 1 | 3 min | - |", "| tester (old run) |", "| `cccccccc` | tester |",
        "Review rounds: 2 (CHANGES REQUIRED, APPROVE)", "2 runs, 1 failed", "files changed during the run", "Blocked pushes: 1", "not reviewed",
        "1 of 14 events belong to no logged session", "| 20.0k | 50.0k | 90.0k | 3.0M |", "| **total** | | | 10 | | | | 4.0M |", "75 % of the cache reads",
    ], ["another branch", "bbbbbbbb", "999.0M", "helper", "orchestrator", "test-writer"]);
    run("an unknown branch", 1, ["The log has: stage-9/01-x, other"], [], ["nope"]);
    run("no branch", 1, ["usage:"], [], []);

    // The token counts of a transcript name its subagents by their metadata: here an invented one under each name.
    const usage = join(resolve(scripts, "..", ".."), ".claude/skills/token-usage/scripts/token-usage.mjs");
    const reply = JSON.stringify({ timestamp: at(0), message: { id: "m1", role: "assistant", model: "m", content: [], usage: { input_tokens: 1 } } });
    write(repo, "transcripts/s.jsonl", `${reply}\n`);
    for (const [file, meta] of [["a", { agentType: "test-writer", description: "slice 1" }], ["b", { agentType: "tester" }], ["c", { agentType: "test-writer" }]]) {
        write(repo, `transcripts/s/subagents/${file}.jsonl`, `${reply}\n`);
        write(repo, `transcripts/s/subagents/${file}.meta.json`, JSON.stringify(meta));
    }
    const counted = spawnSync(process.execPath, [usage, "--session", join(repo, "transcripts/s.jsonl"), "--json"], { cwd: repo, encoding: "utf8" });
    const named = counted.status === 0 ? JSON.parse(counted.stdout).agents.map(a => a.agent).sort().join(", ") : "";
    check("token-usage: the old and the new agent name are one agent", named === "main, tester, tester, tester (slice 1)", `exit ${counted.status}. ${named} ${counted.stderr}`);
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
