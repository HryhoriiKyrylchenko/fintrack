// What the orchestrator needs to begin or continue a plan step, gathered without a model (skill run-plan-step):
// the preflight, the step file, the decisions it links, the stage's rules, and the previous step's merge and
// token data.
//
//   node scripts/dev/step-context.mjs <step> [--stage <phase>]     such as 31b; the stage is the one CLAUDE.md names
//
// On `main` the preflight asks whether the step may begin. On the step's own branch the step has begun: then only
// its dependencies and the branch are checked, and the previous step is left out.
//
// Exit code: 0 ready (a check that could not be made is marked "?"), 1 the preflight failed and nothing else is
// printed, 2 wrong use. It runs `git fetch` and reads GitHub with `gh`; it changes no file and no branch.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const plans = join(repoRoot, "docs", "plans");
// The self-test puts a script in place of gh.
const ghPrograms = process.env.FINTRACK_GH_SCRIPT ? [[process.execPath, process.env.FINTRACK_GH_SCRIPT]] : [["gh"], ["C:/Program Files/GitHub CLI/gh.exe"]];

const { number, stage } = parse(process.argv.slice(2));
const rows = stepRows();
const index = rows.findIndex(row => row.number === number);
if (index < 0) usage(`stage ${stage} has no step ${number}.`);
const step = rows[index];
const stepText = read(step.file);
const branch = branchOf(step, stepText);

const fetched = git(["fetch", "--quiet", "origin"]) !== null;
const current = git(["branch", "--show-current"]) ?? "";
const continuing = current === branch;
const previous = continuing ? null : rows.slice(0, index).findLast(row => row.status === "done");
const previousBranch = previous && branchOf(previous, read(previous.file));
const previousPull = previousBranch ? pullOf(previousBranch) : null;

const lines = preflight();
const failed = lines.filter(([mark]) => mark === "FAIL").length, unknown = lines.filter(([mark]) => mark === "?").length;
console.log(`# Step ${number} of stage ${stage}: ${step.title} (${step.complexity})\n`);
console.log(`Agent: ${step.agent}\nFile: ${step.file}\nBranch: ${branch}${continuing ? " (checked out: the step has begun)" : ""}\n`);
console.log("## Preflight\n");
for (const [mark, text] of lines) console.log(`- ${mark.padEnd(4)} ${text}`);
if (failed) {
    console.log(`\nNot ready: ${failed} failed. Do not begin; tell the developer what is missing.`);
    process.exit(1);
}
console.log(`\n${unknown ? `Ready, but ${unknown} could not be checked: check by hand, or ask.` : "Ready."}${continuing ? "" : ` Next: git switch -c ${branch}`}\n`);

console.log(`## The step file\n\n${stepText.trim()}\n`);
printDecisions();
printRules();
if (previous) printPrevious();

// ---- Preflight ----

function preflight() {
    const result = [];
    const add = (ok, good, bad) => result.push(ok === null ? ["?", `${good}: could not be checked`] : ok ? ["ok", good] : ["FAIL", bad]);

    if (step.status === "blocked") result.push(["FAIL", "the step is blocked; the reason is in its file"]);
    const open = step.dependsOn.filter(name => rows.find(row => row.number === name)?.status !== "done");
    add(open.length === 0, `depends on ${step.dependsOnText}`, `not done yet: ${open.join(", ")}`);
    if (continuing) {
        const behind = git(["rev-list", "--count", "HEAD..origin/main"]);
        if (behind !== "0") result.push(["note", behind === null ? "origin/main was not found" : `main has ${behind} newer commits`]);
        return result;
    }

    if (step.status !== "todo" && step.status !== "blocked") result.push(["FAIL", `the step's status is "${step.status}", not "todo"`]);
    add(git(["status", "--porcelain"]) === "", "the working tree is clean", "the working tree has changes that are not committed");
    add(current === "main", "on main", `on "${current || "no branch"}", neither main nor ${branch}`);
    const head = git(["rev-parse", "HEAD"]), main = git(["rev-parse", "--verify", "--quiet", "origin/main"]);
    if (current === "main") add(fetched && main ? head === main : null, "main is what GitHub has", "main differs from origin/main: git pull");
    const exists = [branch, `origin/${branch}`].filter(name => git(["rev-parse", "--verify", "--quiet", name]));
    if (exists.length) result.push(["FAIL", `the branch exists already (${exists.join(", ")}): switch to it to continue the step`]);

    if (previous) {
        const name = `step ${previous.number} is merged`;
        add(previousPull === null ? null : previousPull.state === "MERGED", previousPull?.number ? `${name} (PR #${previousPull.number})` : name,
            previousPull?.number ? `PR #${previousPull.number} of step ${previous.number} is ${previousPull.state}` : `step ${previous.number} has no pull request from ${previousBranch}`);
    }
    const run = main ? runOf(main) : null;
    add(run === null ? null : run.conclusion === "success", `CI is green on main (${main?.slice(0, 7)})`,
        run?.status ? `CI on main (${main?.slice(0, 7)}) is ${run.conclusion || run.status}` : `CI has not run on main (${main?.slice(0, 7)})`);
    for (const pull of gh(["pr", "list", "--state", "open", "--json", "number,title,author"]) ?? []) {
        if (!pull.author?.is_bot) result.push(["note", `PR #${pull.number} is still open: ${pull.title}`]);
    }
    return result;
}

// ---- Output ----

function printDecisions() {
    const file = join(plans, `stage-${stage}`, "decisions.md");
    if (!existsSync(file)) return;
    const all = readFileSync(file, "utf8");
    // A linked decision is printed; one that is only mentioned is named.
    const linked = [...new Set([...stepText.matchAll(/decisions\.md#([a-z]+\d+)/gi)].map(match => match[1].toLowerCase()))];
    const named = [...new Set([...stepText.matchAll(/\b([A-Z]\d{1,2})\b/g)].map(match => match[1].toLowerCase()))]
        .filter(id => !linked.includes(id) && all.includes(`<a id="${id}"></a>`));
    if (linked.length) console.log("## The decisions it links\n");
    for (const id of linked) {
        const start = all.indexOf(`<a id="${id}"></a>`);
        if (start < 0) { console.log(`${id.toUpperCase()}: not found in decisions.md\n`); continue; }
        const text = all.slice(all.indexOf("\n", start)).trimStart();
        const end = text.slice(1).search(/^(?:## |<a id=")/m);
        console.log(`${(end < 0 ? text : text.slice(0, end + 1)).trim().replace(/^## /, "### ")}\n`);
    }
    if (named.length) console.log(`Named without a link (read one in stage-${stage}/decisions.md only if the work needs it): ${named.map(id => id.toUpperCase()).join(", ")}\n`);
}

function printRules() {
    const match = /^## Rules for every step\s*\n([\s\S]*?)(?=^## )/m.exec(read(`docs/plans/stage-${stage}-plan.md`));
    if (match) console.log(`## Rules for every step\n\n${match[1].trim()}\n`);
}

function printPrevious() {
    console.log(`## The previous step (${previous.number}), to record in the first commit\n`);
    if (/Merged as PR/.test(read(previous.file))) console.log(`Merge note: ${previous.file} has it.\n`);
    else console.log(`Merge note, missing in ${previous.file}:\n${mergeNote()}\n`);

    const results = join(repoRoot, ".claude", "skills", "token-usage", "results.md");
    if (existsSync(results) && new RegExp(`^### Step ${previous.number} `, "m").test(readFileSync(results, "utf8"))) {
        console.log("Token usage: results.md has it.");
        return;
    }
    console.log("Token usage, missing in .claude/skills/token-usage/results.md:");
    try {
        console.log(execFileSync(process.execPath, [join(repoRoot, ".claude", "skills", "token-usage", "scripts", "token-usage.mjs"), "--branch", previousBranch], { cwd: repoRoot, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] }).trim());
    } catch (error) {
        console.log(`not measured: ${String(error.stderr || error.message).trim().split("\n")[0]}`);
    }
}

function mergeNote() {
    const commit = previousPull?.mergeCommit?.oid;
    if (!commit) return "GitHub could not be asked: write it by hand.";
    const run = runOf(commit);
    if (run?.conclusion !== "success") return `PR #${previousPull.number} (\`${commit.slice(0, 7)}\`); CI on that commit is ${run?.conclusion || run?.status || "not known"}: write the note by hand.`;
    const log = gh(["run", "view", String(run.databaseId), "--log"], false) ?? "";
    const count = key => [...log.matchAll(new RegExp(`\\b${key}:\\s*(\\d+)`, "g"))].at(-1)?.[1] ?? "?";
    const checks = previousPull.statusCheckRollup ?? [];
    const pullGreen = checks.length > 0 && checks.every(c => ["SUCCESS", "SKIPPED", "NEUTRAL"].includes(c.conclusion || c.state));
    return `- *Merged as PR #${previousPull.number} (\`${commit.slice(0, 7)}\`); CI ${pullGreen ? "green on the pull request and on" : "not all green on the pull request, green on"} \`main\` (${count("total")} tests, ${count("skipped")} explicit skipped).*`;
}

// ---- The plan ----

// | 31b | [Title](stage-2/31b-name.md) | C | agent | 31 | todo |
function stepRows() {
    const found = [];
    for (const line of read(`docs/plans/stage-${stage}-plan.md`).split("\n")) {
        const match = /^\| (\d+[a-z]?) \| \[(.+?)\]\((.+?\.md)\) \| (.+?) \| (.+) \| (.+?) \| (\S+) \|$/.exec(line.trim());
        if (match) found.push({ number: match[1], title: match[2], file: `docs/plans/${match[3]}`, complexity: match[4], agent: match[5], dependsOnText: match[6], status: match[7] });
    }
    for (const [i, row] of found.entries()) row.dependsOn = dependencies(row.dependsOnText, found, i);
    return found;
}

// "31b, 32", "2 to 13", "all" or "approval".
function dependencies(text, all, position) {
    if (/\ball\b/.test(text)) return all.slice(0, position).map(row => row.number);
    const names = new Set();
    for (const [, first, last] of text.matchAll(/(\d+[a-z]?)(?:\s*(?:to|-)\s*(\d+[a-z]?))?/g)) {
        const from = all.findIndex(row => row.number === first), to = last ? all.findIndex(row => row.number === last) : from;
        if (from < 0 || to < from) names.add(last ? `${first} to ${last}` : first);
        else for (const row of all.slice(from, to + 1)) names.add(row.number);
    }
    return [...names];
}

function branchOf(row, text) {
    return /Branch: `([^`]+)`/.exec(text)?.[1] ?? row.file.replace(/^docs\/plans\//, "").replace(/\.md$/, "");
}

// ---- Helpers ----

function pullOf(name) {
    const pulls = gh(["pr", "list", "--state", "all", "--head", name, "--json", "number,state,mergeCommit,statusCheckRollup"]);
    return pulls && (pulls.find(pull => pull.state === "MERGED") ?? pulls[0] ?? { state: "missing" });
}

// The newest CI run of a commit; an empty object without one, null when GitHub cannot be asked.
function runOf(commit) {
    const runs = gh(["run", "list", "--workflow", "ci.yml", "--branch", "main", "--commit", commit, "--limit", "1", "--json", "databaseId,status,conclusion"]);
    return runs && (runs[0] ?? {});
}

function gh(args, json = true) {
    for (const [program, ...first] of ghPrograms) {
        try {
            const output = execFileSync(program, [...first, ...args], { cwd: repoRoot, encoding: "utf8", maxBuffer: 256 * 1024 * 1024, stdio: ["ignore", "pipe", "ignore"] });
            return json ? JSON.parse(output) : output;
        } catch { /* not at this place, not logged in, or offline */ }
    }
    return null;
}

function git(args) {
    try {
        return execFileSync("git", args, { cwd: repoRoot, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] }).trim();
    } catch { return null; }
}

function read(path) {
    return readFileSync(join(repoRoot, path), "utf8").replace(/\r\n/g, "\n");
}

function parse(args) {
    const at = args.indexOf("--stage");
    const chosen = at >= 0 ? args.splice(at, 2)[1] : /Plan index: `docs\/plans\/stage-(\w+)-plan\.md`/.exec(read("CLAUDE.md"))?.[1];
    const known = readdirSync(plans).map(name => /^stage-(\w+)-plan\.md$/.exec(name)?.[1]).filter(name => name && existsSync(join(plans, `stage-${name}`)));
    if (args.length !== 1 || !/^\d+[a-z]?$/.test(args[0])) usage("name one step.");
    if (!known.includes(chosen)) usage(`no stage "${chosen ?? ""}" with step files; there is: ${known.join(", ")}.`);
    return { number: args[0].replace(/^0+(?=\d)/, ""), stage: chosen };
}

function usage(problem) {
    console.error(`step-context: ${problem}\nusage: node scripts/dev/step-context.mjs <step> [--stage <phase>]`);
    process.exit(2);
}
