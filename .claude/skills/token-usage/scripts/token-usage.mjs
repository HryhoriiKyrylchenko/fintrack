// Token usage of a Claude Code session and its subagents, read from the local transcripts that Claude Code
// keeps under ~/.claude/projects/<this repository>/. Used to compare plan steps (../results.md).
// Reads local files only; prints counts, never transcript text. No npm package.
//
// Usage:
//   node .claude/skills/token-usage/scripts/token-usage.mjs --list [--grep <text>]   sessions, newest first: start, size, mentions of <text>
//   node .claude/skills/token-usage/scripts/token-usage.mjs --session <id prefix or path to a .jsonl> [--sources | --json | --markdown]
//   node .claude/skills/token-usage/scripts/token-usage.mjs --branch <step branch>   a results.md block per ended session naming it
//
// --markdown prints the session as a block for ../results.md (heading, table, total; the kind and the lesson are left to fill in).
// --branch finds the sessions that have ended (those in .claude/metrics/sessions.jsonl, written by the SessionEnd hook, so never
// the session that runs it) and whose transcript names <step branch>, and prints --markdown for each, oldest first. A session
// that names the branch less than a tenth as often as the session that names it most (one that only mentions it, such as the
// previous step's) is listed as skipped; check it with --session if in doubt.
//
// --json prints the same figures as one JSON line instead of the table (the SessionEnd hook,
// .claude/hooks/session-usage.mjs, appends it to .claude/metrics/sessions.jsonl).
//
// The session table has one row per agent (the orchestrator is "main"):
//   first ctx      context of the agent's first turn (system prompt, CLAUDE.md, agent file, the brief)
//   ctx at Agent   the orchestrator's context when it first delegates (what it read while planning)
//   peak ctx       the largest context of any turn
//   cache read     tokens re-read from the prompt cache over all turns: the main cost driver, since
//                  every turn re-reads the whole context (at a fraction of the input price)
// --sources adds, for the orchestrator, the tool results by tool (characters, images) and the largest ones.

import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, join } from "node:path";

const args = parseArgs(process.argv.slice(2));
const projectDir = join(homedir(), ".claude", "projects", process.cwd().replace(/[^A-Za-z0-9]/g, "-"));

if (args.list) {
    list();
} else if (args.branch) {
    byBranch(String(args.branch));
} else if (args.session) {
    report(resolveSession(args.session), Boolean(args.sources), Boolean(args.json), Boolean(args.markdown));
} else {
    console.error("Usage: node .claude/skills/token-usage/scripts/token-usage.mjs --list [--grep <text>] | --session <id or path> [--sources | --json | --markdown] | --branch <step branch>; run it from the repository root.");
    process.exit(1);
}

function list() {
    if (!existsSync(projectDir)) fail(`No transcripts in ${projectDir}; run from the repository root.`);
    const files = readdirSync(projectDir).filter(f => f.endsWith(".jsonl"))
        .map(f => ({ f, mtime: statSync(join(projectDir, f)).mtimeMs })).sort((a, b) => b.mtime - a.mtime);
    for (const { f } of files) {
        const text = readFileSync(join(projectDir, f), "utf8");
        const start = (text.match(/"timestamp":"([^"]+)"/) ?? [])[1] ?? "?";
        const hits = args.grep ? ` ${args.grep}: ${text.split(args.grep).length - 1}` : "";
        console.log(`${f.slice(0, 8)}  ${start.slice(0, 16)}  ${Math.round(text.length / 1024)} KB${hits}`);
    }
}

function byBranch(branch) {
    const log = join(process.cwd(), ".claude", "metrics", "sessions.jsonl");
    if (!existsSync(log)) fail(`No session log at ${log}: the SessionEnd hook is not registered on this machine.`);
    const ended = new Map();
    for (const o of readJsonl(log)) if (o.session) ended.set(o.session, o.from ?? "");
    const found = [...ended].map(([id, from]) => ({ id, from, file: join(projectDir, `${id}.jsonl`) }))
        .filter(x => existsSync(x.file))
        .map(x => ({ ...x, mentions: readFileSync(x.file, "utf8").split(branch).length - 1 }))
        .filter(x => x.mentions > 0)
        .sort((a, b) => a.from.localeCompare(b.from));
    if (found.length === 0) fail(`No ended session names ${branch}.`);
    const most = Math.max(...found.map(x => x.mentions));
    for (const x of found.filter(x => x.mentions * 10 < most)) {
        console.log(`<!-- skipped session ${x.id.slice(0, 8)}: names ${branch} only ${x.mentions} times -->`);
    }
    for (const x of found.filter(x => x.mentions * 10 >= most)) {
        console.log(`<!-- session ${x.id.slice(0, 8)}: names ${branch} ${x.mentions} times -->`);
        report(x.file, false, false, true);
        console.log("");
    }
}

function resolveSession(s) {
    if (s.endsWith(".jsonl") && existsSync(s)) return s;
    const match = existsSync(projectDir) ? readdirSync(projectDir).filter(f => f.startsWith(s) && f.endsWith(".jsonl")) : [];
    if (match.length !== 1) fail(`${match.length} sessions match "${s}" in ${projectDir}.`);
    return join(projectDir, match[0]);
}

function report(file, sources, json, markdown) {
    const rows = [["main", analyse(file)]];
    const subDir = join(file.replace(/\.jsonl$/, ""), "subagents");
    if (existsSync(subDir)) {
        for (const f of readdirSync(subDir).filter(f => f.endsWith(".jsonl")).sort()) {
            const meta = join(subDir, f.replace(/\.jsonl$/, ".meta.json"));
            let name = f;
            if (existsSync(meta)) {
                const m = JSON.parse(readFileSync(meta, "utf8"));
                // The agent `test-writer` is `tester` since plan 2c step 2: both are the same agent.
                const type = m.agentType === "test-writer" ? "tester" : m.agentType ?? "agent";
                name = `${type}${m.description ? ` (${m.description})` : ""}`;
            }
            rows.push([name, analyse(join(subDir, f))]);
        }
        rows.splice(1, rows.length - 1, ...rows.slice(1).sort((a, b) => a[1].from.localeCompare(b[1].from)));
    }
    if (json) {
        const agents = rows.map(([name, t]) => ({ agent: name, ...t }));
        const sum = key => agents.reduce((s, a) => s + a[key], 0);
        console.log(JSON.stringify({
            session: basename(file, ".jsonl"), from: agents[0].from, to: agents[0].to, agents,
            total: { turns: sum("turns"), cacheWrite: sum("cacheWrite"), cacheRead: sum("cacheRead"), output: sum("output"), input: sum("input") },
        }));
        return;
    }
    if (markdown) {
        printMarkdown(basename(file, ".jsonl"), rows);
        return;
    }
    const k = n => `${(n / 1000).toFixed(1)}k`;
    console.log(`Session ${basename(file, ".jsonl")}`);
    console.log("agent | model | turns | first ctx | ctx at Agent | peak ctx | cache write | cache read | output | time (UTC)");
    const total = { turns: 0, cacheWrite: 0, cacheRead: 0, output: 0, input: 0 };
    for (const [name, t] of rows) {
        for (const key of Object.keys(total)) total[key] += t[key];
        console.log([name, t.model, t.turns, k(t.firstCtx), t.agentCtx === null ? "-" : k(t.agentCtx), k(t.peakCtx),
            k(t.cacheWrite), k(t.cacheRead), k(t.output), `${t.from.slice(5, 16)} to ${t.to.slice(11, 16)}`].join(" | "));
    }
    console.log(["TOTAL", "", total.turns, "", "", "", k(total.cacheWrite), k(total.cacheRead), k(total.output),
        `uncached input ${k(total.input)}`].join(" | "));
    if (sources) printSources(file);
}

// The block format of ../results.md ("Later steps"); k = thousand, M = million tokens.
function printMarkdown(session, rows) {
    const k = n => `${(n / 1000).toFixed(1)}k`;
    const m = n => `${(n / 1e6).toFixed(1)}M`;
    const model = id => /opus/i.test(id) ? "Opus" : /sonnet/i.test(id) ? "Sonnet" : /haiku/i.test(id) ? "Haiku" : /fable/i.test(id) ? "Fable" : id;
    console.log(`### Step N (kind), session \`${session.slice(0, 8)}\``);
    console.log("");
    console.log("| Agent | Model | Turns | Context at 1st delegation | Peak context | Cache reads | Output |");
    console.log("|---|---|---|---|---|---|---|");
    let turns = 0, cacheRead = 0, output = 0;
    for (const [name, t] of rows) {
        turns += t.turns; cacheRead += t.cacheRead; output += t.output;
        console.log(`| ${name} | ${model(t.model)} | ${t.turns} | ${t.agentCtx === null ? "-" : k(t.agentCtx)} | ${k(t.peakCtx)} | ${m(t.cacheRead)} | ${k(t.output)} |`);
    }
    console.log(`| **total** | | ${turns} | | | ${m(cacheRead)} | ${k(output)} |`);
    console.log("");
    console.log("Lesson: ");
}

// One turn is one assistant message; a message is logged once per content block, so count each ID once.
function analyse(file) {
    const turns = new Map();
    let agentCtx = null, from = "", to = "";
    for (const o of readJsonl(file)) {
        if (o.timestamp) { from ||= o.timestamp; to = o.timestamp; }
        const m = o.message;
        if (!m || m.role !== "assistant" || !m.usage || !m.id) continue;
        turns.set(m.id, m);
        const delegates = Array.isArray(m.content) && m.content.some(c => c.type === "tool_use" && (c.name === "Agent" || c.name === "Task"));
        if (delegates && agentCtx === null) agentCtx = context(m.usage);
    }
    const t = { model: "", turns: 0, firstCtx: 0, agentCtx, peakCtx: 0, input: 0, cacheWrite: 0, cacheRead: 0, output: 0, from, to };
    for (const m of turns.values()) {
        const u = m.usage;
        if (t.turns === 0) { t.firstCtx = context(u); t.model = m.model; }
        t.turns++;
        t.input += u.input_tokens ?? 0;
        t.cacheWrite += u.cache_creation_input_tokens ?? 0;
        t.cacheRead += u.cache_read_input_tokens ?? 0;
        t.output += u.output_tokens ?? 0;
        t.peakCtx = Math.max(t.peakCtx, context(u));
    }
    return t;
}

function context(u) {
    return (u.input_tokens ?? 0) + (u.cache_creation_input_tokens ?? 0) + (u.cache_read_input_tokens ?? 0);
}

function printSources(file) {
    const calls = new Map();
    const byTool = new Map();
    const results = [];
    for (const o of readJsonl(file)) {
        const content = o.message?.content;
        if (!Array.isArray(content)) continue;
        for (const p of content) {
            if (p.type === "tool_use") {
                const detail = p.input?.file_path ?? p.input?.description ?? p.input?.command ?? p.input?.pattern ?? "";
                calls.set(p.id, [p.name, String(detail).replace(/\s+/g, " ").slice(0, 80)]);
            } else if (p.type === "tool_result") {
                const [tool, detail] = calls.get(p.tool_use_id) ?? ["?", ""];
                const parts = Array.isArray(p.content) ? p.content : [{ type: "text", text: String(p.content ?? "") }];
                let chars = 0, images = 0;
                for (const q of parts) { if (q.type === "image") images++; else chars += (q.text ?? "").length; }
                const t = byTool.get(tool) ?? { calls: 0, chars: 0, images: 0 };
                t.calls++; t.chars += chars; t.images += images;
                byTool.set(tool, t);
                results.push([chars, tool, detail]);
            }
        }
    }
    console.log("\nOrchestrator tool results: tool | calls | characters (about tokens) | images");
    for (const [tool, t] of [...byTool].sort((a, b) => b[1].chars - a[1].chars)) {
        console.log(`${tool} | ${t.calls} | ${t.chars} (~${Math.round(t.chars / 4000)}k) | ${t.images}`);
    }
    console.log("\nLargest results: characters | tool | target");
    for (const [chars, tool, detail] of results.sort((a, b) => b[0] - a[0]).slice(0, 12)) console.log(`${chars} | ${tool} | ${detail}`);
}

function* readJsonl(file) {
    for (const line of readFileSync(file, "utf8").split("\n")) {
        if (!line.trim()) continue;
        try { yield JSON.parse(line); } catch { /* a partly written last line */ }
    }
}

function parseArgs(argv) {
    const result = {};
    for (let i = 0; i < argv.length; i++) {
        if (!argv[i].startsWith("--")) continue;
        const key = argv[i].slice(2);
        const next = argv[i + 1];
        if (next === undefined || next.startsWith("--")) result[key] = true; else { result[key] = next; i++; }
    }
    return result;
}

function fail(message) {
    console.error(message);
    process.exit(1);
}
