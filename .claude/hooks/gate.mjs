// The gates of the development workflow (docs/plans/workflow-plan.md, W2), registered in .claude/settings.json.
// A change is pushed only after scripts/dev/verify.ps1 passed and code-reviewer approved exactly this content.
//
// Hook events:
//   SubagentStart, SubagentStop  one log line per agent run; for code-reviewer, the verdict is recorded
//   PreToolUse                   `git push` and `gh pr create` need both gates; no subagent writes with git or
//                                gh; nobody merges a pull request; some agents may not edit some folders
// Command line:
//   node .claude/hooks/gate.mjs status                         the gates of the working tree and of HEAD, and the
//                                                              session's context size
//   node .claude/hooks/gate.mjs tree                           the hash of the working tree
//   node .claude/hooks/gate.mjs hashes                         that hash, and the hash without the documents
//   node .claude/hooks/gate.mjs full-pass <code>               the last full pass on that code: time, Sonar line
//   node .claude/hooks/gate.mjs context                        only the line with the session's context size
//   node .claude/hooks/gate.mjs record <pass|fail> <tree> [<code> [full <Sonar line>]]
//                                                              only scripts/dev/verify.ps1 calls this
//
// A record belongs to a hash of the content: every tracked and untracked file that git does not ignore, without
// docs/plans/ (a Result note is written after the checks). So a commit keeps a gate, an edit makes it stale,
// and undoing the edit makes it valid again. Records are in .claude/state/, the log in .claude/metrics/
// (both ignored by git).
//
// A second hash leaves out the documents (docs/, *.md in the root and in .claude/). A full run of verify.ps1 (both
// builds, all tests, Sonar) that passed is recorded for it, so that a later change of documents only does not need
// them again. A failed run on the same code takes that record away. It opens no gate by itself: a push still needs
// a `verify` pass for exactly the content.
//
// These hooks prevent mistakes; they are no security boundary. That is the ruleset on `main`.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { appendFileSync, copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const stateDir = join(repoRoot, ".claude", "state");
const logFile = join(repoRoot, ".claude", "metrics", "events.jsonl");
const exempt = "docs/plans/";
const keepDays = 30;
// The main session's own agent type. It is never a subagent, so its events are no agent runs.
const mainAgent = "orchestrator";
const onlyTheDeveloperMerges = "only the developer merges a pull request. Report that it is ready, with its address.";

// git subcommands that change nothing. Anything else is a write.
const readOnly = new Set(["status", "log", "diff", "show", "ls-files", "ls-tree", "ls-remote", "grep", "blame", "annotate", "rev-parse", "rev-list",
    "merge-base", "cat-file", "check-ignore", "check-attr", "describe", "shortlog", "for-each-ref", "diff-tree", "diff-index", "diff-files",
    "name-rev", "var", "version", "help", "count-objects", "whatchanged", "cherry", "range-diff", "reflog"]);

if (process.argv[2]) {
    commandLine(process.argv.slice(2));
} else {
    let input = {};
    try { input = JSON.parse(readFileSync(0, "utf8")); } catch { process.exit(0); }
    if (input.hook_event_name === "SubagentStart") {
        quietly(() => agentStarted(input));
    } else if (input.hook_event_name === "SubagentStop") {
        quietly(() => agentStopped(input));
    } else {
        // A crash would let the call through: fail closed. A command without git or gh never gets that far.
        let reason;
        try {
            reason = await checkTool(input);
        } catch (error) {
            reason = `the gate itself failed (${error?.message ?? error}); fix .claude/hooks/gate.mjs and run node .claude/hooks/test-hooks.mjs.`;
        }
        if (reason) {
            process.stderr.write(`Blocked by .claude/hooks/gate.mjs: ${reason}\n`);
            process.exit(2);
        }
    }
}

// ---- Tool calls ----

async function checkTool(call) {
    const tool = String(call.tool_name ?? "");
    if (call.agent_id && call.agent_type === "code-reviewer") reviewSeen(call.agent_id);
    if (/^mcp__.*github/i.test(tool)) {
        if (/merge_pull_request|auto_merge/.test(tool)) return onlyTheDeveloperMerges;
        if (/__(?:push_files|create_or_update_file|delete_file|create_pull_request)$/.test(tool)) return "push and open pull requests with git and gh, so that the gates can check the change.";
        return null;
    }
    if (tool === "Bash" || tool === "PowerShell") return checkCommand(call, String(call.tool_input?.command ?? ""), tool === "PowerShell");
    const file = call.tool_input?.file_path ?? call.tool_input?.notebook_path;
    return file ? checkEdit(call, relative(repoRoot, resolve(call.cwd ?? repoRoot, file)).replace(/\\/g, "/")) : null;
}

function checkEdit(call, path) {
    if (path.startsWith(".claude/state/")) return "gate records are written by scripts/dev/verify.ps1 and the reviewer's verdict only.";
    if (path.startsWith("../") || /^[A-Za-z]:/.test(path)) return null; // outside the repository, such as the scratchpad
    if (call.agent_type === mainAgent && !call.agent_id && /^(?:src|tests)\//.test(path)) {
        return "the orchestrator does not edit code; give the change to the agent that owns the area (skill run-plan-step).";
    }
    if (call.agent_type === "planner" && !path.startsWith("docs/")) return "the planner writes only in docs/.";
    return null;
}

async function checkCommand(call, command, powerShell) {
    if (/\bgate\.mjs["']?\s+record\b/.test(command)) return "only scripts/dev/verify.ps1 records a check. Run that.";
    if (!/\b(?:git|gh)\b/i.test(command)) return null;
    const { gitCommands } = await import("./shell-parts.mjs");
    const commands = gitCommands(command, powerShell);
    const cwd = call.cwd ?? repoRoot;

    if (commands.some(c => c.tool === "gh" && merges(c.args))) return onlyTheDeveloperMerges;
    if (call.agent_id) {
        const write = commands.find(c => c.tool === "git" ? !readsOnly(c.args) : !ghReadsOnly(c.args));
        if (write) {
            return `a subagent does not run \`${write.tool} ${write.args.slice(0, 2).join(" ")}\`; the orchestrator does what git and GitHub need. To undo an edit of yours, write the old content back; to move a file, use mv.`;
        }
        return null;
    }

    const publishing = commands.filter(publishes);
    if (publishing.length === 0) return null;
    if (commands.some(c => c.tool === "git" && !readsOnly(c.args) && !["push", "fetch", "add"].includes(c.args[0]))) {
        return "commit (or switch, or merge) in one command and push in the next, so that the gates check the commit that is pushed.";
    }
    for (const publish of publishing) {
        const dir = publish.dir ? resolve(cwd, publish.dir) : cwd;
        if (!sameRepository(dir)) continue;
        if (publish.tool === "git" && publish.args.some(a => a === "--all" || a === "--mirror" || a === "--branches")) return "push one branch at a time, so that the gates can check it.";
        for (const ref of publish.tool === "git" ? pushedRefs(publish.args.slice(1)) : [option(publish.args, "--head", "-H") ?? "HEAD"]) {
            const missing = publicData(ref, dir) ?? missingGates(ref, dir);
            if (missing) return missing;
        }
    }
    return null;
}

function merges(args) {
    if (args[0] === "pr" && args[1] === "merge") return true;
    return args[0] === "api" && args.some(a => /\/pulls\/[^/]+\/merge\b|\bmergePullRequest\b|\benablePullRequestAutoMerge\b/.test(a));
}

function publishes({ tool, args }) {
    if (tool === "gh") return args[0] === "pr" && ["create", "new"].includes(args[1]);
    return args[0] === "push" && !args.some(a => a === "--dry-run" || a === "-n" || a === "--delete" || a === "-d");
}

function readsOnly(args) {
    const [name, ...rest] = args;
    const plain = rest.filter(a => !a.startsWith("-"));
    const has = (...options) => rest.some(a => options.includes(a.split("=")[0]));
    if (!name || readOnly.has(name)) return true;
    switch (name) {
        case "branch":
            return !rest.some(a => /^-[dDmMcCfu]$|^--(?:delete|move|copy|force|set-upstream|unset-upstream|edit-description)/.test(a))
                && (plain.length === 0 || has("--list", "-l", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at", "--format", "--sort"));
        case "tag": return rest.length === 0 || has("-l", "--list", "--contains", "--points-at");
        case "stash": return ["list", "show"].includes(rest[0]);
        case "worktree": return rest[0] === "list";
        case "remote": return rest.length === 0 || ["-v", "--verbose", "show", "get-url"].includes(rest[0]);
        case "config": return ["get", "list"].includes(rest[0]) || has("--get", "--get-all", "--get-regexp", "--list", "-l");
        case "hash-object": return !has("-w");
        default: return false;
    }
}

function ghReadsOnly(args) {
    if (args.length === 0 || args[0].startsWith("-")) return true;
    if (args[0] === "api") return !args.some(a => /^(?:-X|--method|-f|-F|--field|--raw-field|--input)/.test(a));
    return args[0] === "search" || args[0] === "help" || ["view", "list", "diff", "checks", "status", "watch"].includes(args[1]);
}

function option(args, ...names) {
    for (const [i, arg] of args.entries()) {
        if (names.includes(arg)) return args[i + 1] ?? null;
        const name = names.find(n => arg.startsWith(`${n}=`));
        if (name) return arg.slice(name.length + 1);
    }
    return null;
}

// What a push sends: the source of each refspec, or HEAD. An empty source (":name") deletes.
function pushedRefs(args) {
    const values = args.filter((a, i) => !a.startsWith("-") && !["-o", "--push-option", "--repo", "--receive-pack"].includes(args[i - 1]));
    const refs = values.slice(1).map(spec => spec.replace(/^\+/, "").split(":")[0]).filter((ref, i) => ref || !values[i + 1].startsWith(":"));
    return values.length > 1 ? refs : ["HEAD"];
}

function commitOf(ref, dir) {
    return git(["rev-parse", "--verify", "--quiet", `${ref}^{commit}`], true, process.env, dir) ?? git(["rev-parse", "HEAD"], false, process.env, dir);
}

function missingGates(ref, dir) {
    const commit = commitOf(ref, dir);
    if (onlyExempt(commit)) return null;
    const tree = committedTree(commit);
    const { verify, review } = recordsOf(tree);
    const missing = [];
    if (verify?.result !== "pass") missing.push(verify ? "scripts/dev/verify.ps1 failed on this content" : "scripts/dev/verify.ps1 has not passed on exactly this content");
    if (review?.verdict !== "APPROVE") missing.push(review ? `code-reviewer's verdict on this content is ${review.verdict}${review.note ? ` (${review.note})` : ""}` : "code-reviewer has not reviewed exactly this content");
    if (missing.length === 0) return null;
    log({ event: "blocked", ref, tree, missing });
    const uncommitted = workingTree() === tree ? "" : " The working tree also differs from this commit.";
    return `${missing.join("; ")}.${uncommitted} A change after a check makes it stale (only ${exempt} is exempt). See node .claude/hooks/gate.mjs status.`;
}

// The last look before the change is public: every commit that is pushed, with what needs no gates (a Result
// note) and what a later commit took out again.
function publicData(ref, dir) {
    try {
        execFileSync(process.execPath, [join(repoRoot, "scripts", "dev", "hygiene.mjs"), "--commits", commitOf(ref, dir)], { cwd: dir, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
        return null;
    } catch (error) {
        return `scripts/dev/hygiene.mjs is not clean:\n${String(error.stdout || error.stderr || error.message).trim().slice(0, 2000)}`;
    }
}

function onlyExempt(commit) {
    const base = ["origin/main", "main"].map(name => git(["merge-base", name, commit], true)).find(Boolean);
    if (!base) return false;
    return git(["diff", "--name-only", "--no-renames", "-z", base, commit]).split("\0").filter(Boolean).every(path => path.startsWith(exempt));
}

// ---- Agents ----

function agentStarted({ agent_type: agent, agent_id: id }) {
    if (agent === mainAgent) return;
    log({ event: "agent-start", agent, id });
    if (agent === "code-reviewer") reviewSeen(id);
}

// The content that a review began with. A resumed reviewer may start without a start event: then its first
// command counts.
function reviewSeen(id) {
    const file = reviewStart(id);
    if (existsSync(file)) return;
    mkdirSync(stateDir, { recursive: true });
    writeFileSync(file, JSON.stringify({ tree: workingTree(), at: new Date().toISOString() }));
}

function reviewStart(id) {
    return join(stateDir, `review-${String(id).replace(/[^\w-]/g, "_")}.start.json`);
}

function agentStopped({ agent_type: agent, agent_id: id, last_assistant_message: message, stop_hook_active: again }) {
    if (!agent || agent === mainAgent) return; // without a type: a helper of Claude Code itself
    if (agent !== "code-reviewer") {
        log({ event: "agent-stop", agent, id, ...(agent === "plan-reviewer" ? { verdict: verdictOf(message) } : {}) });
        return;
    }
    const tree = workingTree();
    const started = readJson(reviewStart(id));
    let verdict = verdictOf(message), note = "";
    const blocking = /^#+\s*\[?(?:CRITICAL|MAJOR)\b/m.test(String(message ?? ""));
    // A second stop of a review that is already recorded: it can only take the approval back.
    if (!started && recordsOf(tree).review?.agent === id) {
        if (verdict !== "CHANGES REQUIRED" && !blocking) return;
        record("review", tree, { verdict: "CHANGES REQUIRED", note: "", agent: id });
        log({ event: "agent-stop", agent, id, tree, verdict: "CHANGES REQUIRED" });
        return;
    }
    if (!again) {
        if (!verdict) return sendBack("your reply has no verdict line. Send the whole review again, starting with `## Verdict: APPROVE` or `## Verdict: CHANGES REQUIRED`.");
        if (verdict === "APPROVE" && blocking) return sendBack("the verdict is APPROVE, but the review lists a CRITICAL or MAJOR finding. Send the whole review again: with CHANGES REQUIRED, or without the finding if it is resolved.");
    }
    if (!verdict) [verdict, note] = ["INVALID", "no verdict line"];
    else if (verdict === "APPROVE" && blocking) [verdict, note] = ["CHANGES REQUIRED", "it lists a CRITICAL or MAJOR finding"];
    if (!started) [verdict, note] = ["INVALID", "the start of the review is not known; start a new one"];
    else if (started.tree !== tree) [verdict, note] = ["INVALID", "files changed during the review; review again"];

    record("review", tree, { verdict, note, agent: id });
    rmSync(reviewStart(id), { force: true });
    log({ event: "agent-stop", agent, id, tree, verdict, note });
    process.stdout.write(JSON.stringify({ systemMessage: `Review recorded: ${verdict}${note ? ` (${note})` : ""}.` }));
}

function sendBack(reason) {
    process.stdout.write(JSON.stringify({ decision: "block", reason }));
}

// The one verdict line of a review; null without one, or with two that differ.
function verdictOf(message) {
    const found = new Set([...String(message ?? "").matchAll(/^\s*(?:#+\s*|\*\*)?Verdict:\s*\**\s*(APPROVE|CHANGES REQUIRED)[*.\s]*$/gim)].map(match => match[1].toUpperCase()));
    return found.size === 1 ? [...found][0] : null;
}

// ---- Command line ----

function commandLine([name, ...args]) {
    const [result, tree, code, scope, sonar] = args;
    if (name === "tree") {
        console.log(workingTree());
    } else if (name === "hashes") {
        // From one look at the files, so that both belong to the same content.
        const files = workingFiles();
        console.log(`${digest(files)} ${digest(files.filter(([path]) => !isDocument(path)))}`);
    } else if (name === "full-pass" && isHash(args[0])) {
        const full = readJson(join(stateDir, `${args[0]}.code.json`));
        if (full?.result === "pass" && full.sonar) console.log(`${full.at.slice(0, 10)} ${full.at.slice(11, 16)} UTC\n${full.sonar}`);
    } else if (name === "context") {
        printContext();
    } else if (name === "record" && ["pass", "fail"].includes(result) && tree && (!code || isHash(code))) {
        const changed = workingTree() !== tree;
        const outcome = changed ? "fail" : result;
        record("verify", tree, { result: outcome, ...(changed ? { note: "files changed during the run" } : {}) });
        if (code && outcome === "fail") rmSync(join(stateDir, `${code}.code.json`), { force: true });
        else if (code && scope === "full" && sonar) record("code", code, { result: "pass", sonar });
        log({ event: "verify", tree, result: outcome, changed });
        if (changed) console.log("Files changed during the run.");
        process.exit(changed ? 1 : 0);
    } else if (name === "status") {
        const working = workingTree(), head = committedTree("HEAD");
        console.log(describe("Working tree", working));
        console.log(head === working ? "HEAD          the same content" : describe("HEAD", head));
        if (onlyExempt("HEAD")) console.log(`HEAD differs from main only in ${exempt} or not at all: a push needs no gates.`);
        printContext();
    } else {
        console.error("usage: node .claude/hooks/gate.mjs status | tree");
        process.exit(2);
    }
}

function describe(title, tree) {
    const { verify, review } = recordsOf(tree);
    const shown = (entry, value) => entry ? `${value}${entry.note ? ` (${entry.note})` : ""}, ${entry.at}` : "none";
    return `${title.padEnd(13)} ${tree.slice(0, 12)}  verify: ${shown(verify, verify?.result)}  review: ${shown(review, review?.verdict)}`;
}

// ---- The session's context ----

// The orchestrator hands over above a size that nothing else tells it. The size is that of the last request of the
// main session in its transcript. Without one, nothing is printed: this is a hint and must never fail a command.
// Only the number leaves the transcript.
function printContext() {
    try {
        const id = process.env.CLAUDE_CODE_SESSION_ID;
        if (!id || !/^[\w-]+$/.test(id)) return;
        const projects = join(process.env.CLAUDE_CONFIG_DIR || join(homedir(), ".claude"), "projects");
        const file = readdirSync(projects).map(name => join(projects, name, `${id}.jsonl`)).find(existsSync);
        if (!file) return;
        const lines = readFileSync(file, "utf8").split("\n");
        for (let i = lines.length - 1; i >= 0; i--) {
            // Most lines have no usage, and some are large: they are not parsed.
            if (!lines[i].includes("\"usage\"")) continue;
            let entry;
            try { entry = JSON.parse(lines[i]); } catch { continue; } // the last line can be half written
            const usage = entry?.message?.usage;
            if (!usage || entry.type !== "assistant" || entry.isSidechain) continue;
            const tokens = [usage.input_tokens, usage.cache_read_input_tokens, usage.cache_creation_input_tokens].reduce((sum, n) => sum + (Number(n) || 0), 0);
            // A reply that Claude Code made up itself (an API error) counts nothing.
            if (tokens === 0) continue;
            console.log(`${"Context".padEnd(13)} ${Math.round(tokens / 1000)}k tokens (hand over after phase 3 above 150k)`);
            return;
        }
    } catch {
        // No transcript that can be read: no line.
    }
}

// ---- Content hashes and records ----

function committedTree(commit) {
    // <mode> <type> <object>\t<path>
    return digest(git(["ls-tree", "-r", "-z", "--full-tree", commit]).split("\0").filter(Boolean).map(line => {
        const [, mode, object, path] = /^(\d+) \w+ (\w+)\t([\s\S]*)$/.exec(line);
        return [path, mode, object];
    }));
}

function workingTree() {
    return digest(workingFiles());
}

// What no build, test or Sonar rule reads. Everything else counts as code, also scripts, hooks and settings.
function isDocument(path) {
    return path.startsWith("docs/") || /^(?:\.claude\/.*|[^/]+)\.md$/.test(path);
}

function isHash(text) {
    return /^[0-9a-f]{40}$/.test(text ?? "");
}

// The files on disk as they would be committed: staged into a copy of the index, with new objects in a folder that
// is deleted again, so that neither the index nor the repository changes.
function workingFiles() {
    const temp = mkdtempSync(join(tmpdir(), "fintrack-gate-"));
    try {
        const gitPath = name => resolve(repoRoot, git(["rev-parse", "--git-path", name]));
        const index = join(temp, "index"), objects = join(temp, "objects");
        mkdirSync(objects);
        if (existsSync(gitPath("index"))) copyFileSync(gitPath("index"), index);
        const env = { ...process.env, GIT_INDEX_FILE: index, GIT_OBJECT_DIRECTORY: objects, GIT_ALTERNATE_OBJECT_DIRECTORIES: gitPath("objects") };
        git(["add", "-A"], false, env);
        // <mode> <object> <stage>\t<path>
        return git(["ls-files", "-s", "-z"], false, env).split("\0").filter(Boolean).map(line => {
            const [, mode, object, path] = /^(\d+) (\w+) \d\t([\s\S]*)$/.exec(line);
            return [path, mode, object];
        });
    } finally {
        rmSync(temp, { recursive: true, force: true });
    }
}

function digest(entries) {
    const lines = entries.filter(([path]) => !path.startsWith(exempt)).map(([path, mode, object]) => `${mode} ${object} ${path}`);
    return createHash("sha256").update(lines.sort().join("\n")).digest("hex").slice(0, 40);
}

function recordsOf(tree) {
    return { verify: readJson(join(stateDir, `${tree}.verify.json`)), review: readJson(join(stateDir, `${tree}.review.json`)) };
}

function record(kind, tree, data) {
    mkdirSync(stateDir, { recursive: true });
    for (const name of readdirSync(stateDir)) {
        const file = join(stateDir, name);
        if (name.endsWith(".json") && Date.now() - statSync(file).mtimeMs > keepDays * 86400000) rmSync(file, { force: true });
    }
    writeFileSync(join(stateDir, `${tree}.${kind}.json`), JSON.stringify({ ...data, at: new Date().toISOString() }) + "\n");
}

function readJson(file) {
    try { return JSON.parse(readFileSync(file, "utf8")); } catch { return null; }
}

function log(entry) {
    quietly(() => {
        mkdirSync(dirname(logFile), { recursive: true });
        appendFileSync(logFile, JSON.stringify({ at: new Date().toISOString(), branch: git(["branch", "--show-current"], true) ?? "", ...entry }) + "\n");
    });
}

// Measuring and recording must not disturb an agent; a review that was not recorded is noticed at the push.
function quietly(action) {
    try { action(); } catch (error) { process.stderr.write(`gate.mjs: ${error?.message ?? error}\n`); }
}

function sameRepository(dir) {
    const common = from => {
        try {
            return resolve(from, execFileSync("git", ["rev-parse", "--git-common-dir"], { cwd: from, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] }).trim()).toLowerCase();
        } catch { return null; }
    };
    return common(dir) === common(repoRoot);
}

function git(args, optional = false, env = process.env, cwd = repoRoot) {
    try {
        return execFileSync("git", args, { cwd, env, encoding: "utf8", maxBuffer: 64 * 1024 * 1024, stdio: ["ignore", "pipe", "ignore"] }).replace(/\r?\n$/, "");
    } catch (error) {
        if (optional) return null;
        throw new Error(`git ${args[0]} failed: ${error.message}`);
    }
}
