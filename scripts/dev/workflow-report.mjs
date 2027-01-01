// One step's run, from the local logs that the hooks write (.claude/metrics/, ignored by git): the agents that ran,
// the review rounds and verdicts, failed checks, blocked pushes, time and tokens. Counts and names only.
//
//   node scripts/dev/workflow-report.mjs <branch>          such as workflow/02-gates
//
// events.jsonl (gate.mjs) names the branch. sessions.jsonl (session-usage.mjs) names only one branch per session, the
// one it worked on most, so here a session belongs to the branch when an event of the branch falls into it. Its tokens
// are those of the whole session, also for what it did on another branch, and it is logged only when it ends.
//
// Exit code: 0, or 1 when the log has nothing on the branch.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { existsSync, readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const metrics = join(resolve(dirname(fileURLToPath(import.meta.url)), "..", ".."), ".claude", "metrics");
const branch = process.argv[2];
if (!branch) stop("usage: node scripts/dev/workflow-report.mjs <branch>");

// The agent `test-writer` is `tester` since plan 2c step 2: older lines of both logs are the same agent. A name may
// carry a description, "test-writer (slice 1)".
const agentName = name => typeof name === "string" ? name.replace(/^test-writer(?= |$)/, "tester") : name;

const all = readLog("events.jsonl").map(e => ({ ...e, agent: agentName(e.agent) }));
const events = all.filter(entry => entry.branch === branch);
if (events.length === 0) stop(`No events on ${branch}. The log has: ${[...new Set(all.map(entry => entry.branch))].filter(Boolean).join(", ") || "nothing"}.`);

const from = events[0].at, to = events.at(-1).at;
console.log(`# Run of ${branch}\n`);
console.log(`From ${minute(from)} to ${minute(to)} UTC, first to last event: ${duration(from, to)}\n`);
agents();
gates();
tokens();
console.log("Not in the logs: how often the developer was asked, and what the developer found that the gates missed.");

function agents() {
    const runs = [], open = new Map();
    // Older logs have events of the main session's own agent type, which are no agent runs (gate.mjs).
    for (const entry of events.filter(e => e.agent && e.agent !== "orchestrator")) {
        if (entry.event === "agent-start") {
            const run = { agent: entry.agent, id: entry.id, start: entry.at, end: null, verdict: null };
            open.set(entry.id, run);
            runs.push(run);
        } else if (entry.event === "agent-stop") {
            const verdict = entry.verdict ? entry.verdict + (entry.note ? ` (${entry.note})` : "") : null;
            const run = open.get(entry.id);
            // A stop without a start: resumed without a start event, or a second stop of the same run.
            if (run) Object.assign(run, { end: entry.at, verdict });
            else runs.push({ agent: entry.agent, id: entry.id, start: null, end: entry.at, verdict });
            open.delete(entry.id);
        }
    }
    console.log("## Agents\n");
    if (runs.length === 0) { console.log("None.\n"); return; }
    console.log("| Start | Agent | Run | Time | Verdict |\n|---|---|---|---|---|");
    const rounds = new Map();
    for (const run of runs) {
        rounds.set(run.id, (rounds.get(run.id) ?? 0) + 1);
        const time = !run.end ? "no end logged" : run.start ? duration(run.start, run.end) : "no start logged";
        console.log(`| ${minute(run.start ?? run.end)} | ${run.agent} \`${String(run.id).slice(0, 6)}\` | ${rounds.get(run.id)} | ${time} | ${run.verdict ?? "-"} |`);
    }
    console.log("");
}

function gates() {
    const verdicts = events.filter(e => e.event === "agent-stop" && e.agent === "code-reviewer");
    const checks = events.filter(e => e.event === "verify"), failed = checks.filter(e => e.result !== "pass");
    const blocked = events.filter(e => e.event === "blocked");
    console.log("## Gates\n");
    console.log(`- Review rounds: ${verdicts.length}${verdicts.length ? ` (${verdicts.map(e => e.verdict).join(", ")})` : ""}`);
    console.log(`- verify.ps1: ${checks.length} runs, ${failed.length} failed`);
    for (const entry of failed) console.log(`  - ${minute(entry.at)}, content ${entry.tree.slice(0, 12)}${entry.changed ? ": files changed during the run" : ""}`);
    console.log(`- Blocked pushes: ${blocked.length}`);
    for (const entry of blocked) console.log(`  - ${minute(entry.at)}: ${entry.missing.join("; ")}`);
    console.log("");
}

function tokens() {
    // A resumed session has a line per end; the last one is the whole of it.
    const sessions = [...new Map(readLog("sessions.jsonl").map(s => [s.session, s])).values()]
        .filter(s => events.some(e => e.at >= s.from && e.at <= s.to)).sort((a, b) => a.from.localeCompare(b.from));
    const covered = events.filter(e => sessions.some(s => e.at >= s.from && e.at <= s.to)).length;
    console.log("## Tokens\n");
    if (covered < events.length) console.log(`${events.length - covered} of ${events.length} events belong to no logged session: it has not ended yet, or was not measured.\n`);
    if (sessions.length === 0) return;
    console.log("| Session | Agent | Model | Turns | Context at start | At 1st delegation | Peak | Cache reads | Output |\n|---|---|---|---|---|---|---|---|---|");
    const rows = sessions.flatMap(s => s.agents.map(a => ({ session: s.session.slice(0, 8), ...a, agent: agentName(a.agent) })));
    for (const row of rows) {
        console.log(`| \`${row.session}\` | ${row.agent} | ${row.model} | ${row.turns} | ${k(row.firstCtx)} | ${row.agentCtx === null ? "-" : k(row.agentCtx)} | ${k(row.peakCtx)} | ${m(row.cacheRead)} | ${k(row.output)} |`);
    }
    const sum = (list, key) => list.reduce((total, row) => total + row[key], 0);
    const reads = sum(rows, "cacheRead"), main = sum(rows.filter(row => row.agent === "main"), "cacheRead");
    console.log(`| **total** | | | ${sum(rows, "turns")} | | | | ${m(reads)} | ${k(sum(rows, "output"))} |\n`);
    console.log(`The main session has ${reads ? Math.round(main * 100 / reads) : 0} % of the cache reads.\n`);
}

function readLog(name) {
    const file = join(metrics, name);
    if (!existsSync(file)) return [];
    return readFileSync(file, "utf8").split("\n").flatMap(line => {
        try { return line.trim() ? [JSON.parse(line)] : []; } catch { return []; } // a partly written last line
    });
}

function duration(start, end) {
    const seconds = Math.round((Date.parse(end) - Date.parse(start)) / 1000);
    return seconds < 60 ? `${seconds} s` : seconds < 3600 ? `${Math.round(seconds / 60)} min` : `${Math.floor(seconds / 3600)} h ${Math.round(seconds % 3600 / 60)} min`;
}

function minute(at) { return at.slice(0, 16).replace("T", " "); }
function k(n) { return `${(n / 1000).toFixed(1)}k`; }
function m(n) { return `${(n / 1e6).toFixed(1)}M`; }

function stop(problem) {
    console.error(problem);
    process.exit(1);
}
