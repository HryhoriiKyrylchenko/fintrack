// Token usage and cost of a Claude Code session and its subagents, read from the local transcripts that Claude Code
// keeps under ~/.claude/projects/<this repository>/. Used to compare plan steps (../results.md).
// Reads local files only; prints counts and costs, never transcript text. No npm package.
//
// Usage, from the repository root:
//   node .claude/skills/token-usage/scripts/token-usage.mjs --list [--grep <text>]   sessions, newest first: start, size, mentions of <text>
//   node .claude/skills/token-usage/scripts/token-usage.mjs --session <id prefix or path to a .jsonl> [--sources | --json]
//   node .claude/skills/token-usage/scripts/token-usage.mjs --stage <phase>          one table for the branches stage-<phase>/...
//
// --json prints the figures as one JSON line instead of the table (the SessionEnd hook,
// .claude/hooks/session-usage.mjs, appends it to .claude/metrics/sessions.jsonl).
//
// --stage reads that log: per step and kind of agent the sessions, cost, turns and the share of each kind of token in
// the cost. The last line of a session counts. A line without a branch or a cost, or with an unknown cost, is measured
// again from its transcript if that is still there; the log is not rewritten. Sessions of the stage that have a
// transcript and no line (still open, or the hook failed) are named below the table; their cost is not in it.
//
// The session table has one row per agent (the orchestrator is "main"):
//   first ctx      context of the agent's first turn (system prompt, CLAUDE.md, agent file, the brief)
//   ctx at Agent   the orchestrator's context when it first delegates (what it read while planning)
//   peak ctx       the largest context of any turn
//   cache read     tokens re-read from the prompt cache over all turns, since every turn re-reads the whole context
//                  (at a small fraction of the input price)
//   cost (USD)     each turn at its model's price. Cache writes are the largest part of the cost (46 %, reads 29 %,
//                  output 25 %, measured 20 to 31 Dec 2026)
// --sources adds, for the orchestrator, the tool results by tool (characters, images) and the largest ones.
//
// The cost is "unknown", never zero, when a turn with tokens has a model without a price, another speed than
// "standard", or a cache write whose lifetime the transcript does not give.
// Test: node .claude/hooks/test-hooks.mjs.

import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, join } from "node:path";

// Prices in USD per million tokens, list prices at standard speed, read on 2027-01-01 from
// https://platform.claude.com/docs/en/about-claude/pricing
// [input, cache write 5 minutes, cache write 1 hour, cache read, output]
const prices = {
    "claude-fable-5-2": [8, 10, 16, 0.2, 40],
    "claude-fable-5-1": [10, 12.5, 20, 0.25, 50],
    "claude-opus-5-6": [4, 5, 8, 0.2, 20],
    "claude-opus-5-5": [4, 5, 8, 0.2, 20],
    "claude-opus-5": [5, 6.25, 10, 0.5, 25],
    "claude-opus-4-8": [5, 6.25, 10, 0.5, 25],
    "claude-sonnet-5-6": [2, 2.5, 4, 0.1, 10],
    "claude-sonnet-5-5": [2, 2.5, 4, 0.1, 10],
    "claude-sonnet-5": [2, 2.5, 4, 0.2, 10],
    "claude-haiku-5-5": [0.1, 0.125, 0.2, 0.01, 0.5],
    "claude-haiku-4-5": [1, 1.25, 2, 0.1, 5],
};
// A model whose price depends on the length of the prompt: over `over` tokens it costs `price`.
const longPrompt = { "claude-haiku-5-5": { over: 100_000, price: [0.5, 0.625, 1, 0.05, 2.5] } };
const costKinds = ["input", "cacheWrite", "cacheRead", "output"];

const args = parseArgs(process.argv.slice(2));
const projectDir = join(homedir(), ".claude", "projects", process.cwd().replace(/[^A-Za-z0-9]/g, "-"));

if (args.list) {
    list();
} else if (typeof args.stage === "string") {
    stageTable(args.stage);
} else if (args.session) {
    report(resolveSession(args.session), Boolean(args.sources), Boolean(args.json));
} else {
    console.error("Usage: node .claude/skills/token-usage/scripts/token-usage.mjs --list [--grep <text>] | --session <id or path> [--sources | --json] | --stage <phase>; run it from the repository root.");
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

function resolveSession(s) {
    if (s.endsWith(".jsonl") && existsSync(s)) return s;
    const match = existsSync(projectDir) ? readdirSync(projectDir).filter(f => f.startsWith(s) && f.endsWith(".jsonl")) : [];
    if (match.length !== 1) fail(`${match.length} sessions match "${s}" in ${projectDir}.`);
    return join(projectDir, match[0]);
}

// The figures of a session: the line of --json.
function measure(file) {
    const main = analyse(file);
    const rows = [["main", main]];
    const subDir = join(file.replace(/\.jsonl$/, ""), "subagents");
    if (existsSync(subDir)) {
        for (const f of readdirSync(subDir).filter(f => f.endsWith(".jsonl")).sort()) {
            const meta = join(subDir, f.replace(/\.jsonl$/, ".meta.json"));
            let name = f;
            if (existsSync(meta)) {
                const m = JSON.parse(readFileSync(meta, "utf8"));
                const type = agentKind(m.agentType ?? "agent");
                name = `${type}${m.description ? ` (${m.description})` : ""}`;
            }
            rows.push([name, analyse(join(subDir, f))]);
        }
        rows.splice(1, rows.length - 1, ...rows.slice(1).sort((a, b) => a[1].from.localeCompare(b[1].from)));
    }
    const agents = rows.map(([name, { branch, ...t }]) => ({ agent: name, ...t }));
    const sum = key => agents.reduce((s, a) => s + a[key], 0);
    return {
        session: basename(file, ".jsonl"), from: main.from, to: main.to, branch: main.branch, agents,
        total: { turns: sum("turns"), cacheWrite: sum("cacheWrite"), cacheRead: sum("cacheRead"), output: sum("output"), input: sum("input"), cost: addCosts(agents.map(a => a.cost)) },
    };
}

// The agent `test-writer` is `tester` since plan 2c step 2: both are the same agent. A name in an older line of the
// log may carry a description, "test-writer (slice 1)".
function agentKind(name) {
    const kind = name.split(" (")[0];
    return kind === "test-writer" ? "tester" : kind;
}

// The sum of costs; "unknown" when one of them is unknown or missing.
function addCosts(costs) {
    if (costs.some(cost => typeof cost !== "object" || cost === null)) return "unknown";
    const sum = {};
    for (const kind of [...costKinds, "total"]) sum[kind] = usd(costs.reduce((s, cost) => s + cost[kind], 0));
    return sum;
}

// Without the noise of binary fractions.
function usd(amount) { return Math.round(amount * 1e8) / 1e8; }

function report(file, sources, json) {
    const record = measure(file);
    if (json) {
        console.log(JSON.stringify(record));
        return;
    }
    const k = n => `${(n / 1000).toFixed(1)}k`;
    const money = cost => cost === "unknown" ? cost : cost.total.toFixed(2);
    console.log(`Session ${record.session}`);
    console.log("agent | model | turns | first ctx | ctx at Agent | peak ctx | cache write | cache read | output | cost (USD) | time (UTC)");
    for (const t of record.agents) {
        console.log([t.agent, t.model, t.turns, k(t.firstCtx), t.agentCtx === null ? "-" : k(t.agentCtx), k(t.peakCtx),
            k(t.cacheWrite), k(t.cacheRead), k(t.output), money(t.cost), `${t.from.slice(5, 16)} to ${t.to.slice(11, 16)}`].join(" | "));
    }
    const total = record.total;
    console.log(["TOTAL", "", total.turns, "", "", "", k(total.cacheWrite), k(total.cacheRead), k(total.output), money(total.cost),
        `uncached input ${k(total.input)}`].join(" | "));
    if (sources) printSources(file);
}

// ---- The table of a stage ----

function stageTable(phase) {
    const log = join(process.cwd(), ".claude", "metrics", "sessions.jsonl");
    // A resumed session has a line per end; the last one is the whole of it.
    const lines = existsSync(log) ? new Map([...readJsonl(log)].filter(line => line?.session).map(line => [line.session, line])) : new Map();
    const prefix = `stage-${phase}/`;
    const steps = new Map(), stage = tally();
    let unplaced = 0;
    for (let record of lines.values()) {
        if (!record.branch || typeof record.total?.cost !== "object") record = measureAgain(record);
        if (!record.branch) { unplaced++; continue; }
        if (!record.branch.startsWith(prefix)) continue;
        const rest = record.branch.slice(prefix.length);
        const step = /^0*(\d+[a-z]?)(?=-|$)/.exec(rest)?.[1] ?? rest;
        if (!steps.has(step)) steps.set(step, { all: tally(), kinds: new Map() });
        const { all, kinds } = steps.get(step);
        for (const agent of record.agents) {
            const kind = agentKind(agent.agent);
            if (!kinds.has(kind)) kinds.set(kind, tally());
            for (const target of [stage, all, kinds.get(kind)]) add(target, record.session, agent);
        }
    }
    const notPlaced = `Sessions that could not be placed (no branch, and no transcript): ${unplaced}`;
    const missing = notLogged(prefix, lines);
    const notes = `${notPlaced}\nNot logged (still open, or the hook failed): ${missing.length}${missing.length ? ` (${missing.join(", ")})` : ""}`;
    if (steps.size === 0) fail(`No sessions of stage ${phase} in ${log}.\n${notes}`);

    console.log("| Step | Agent | Sessions | Cost (USD) | Turns | Cache writes | Cache reads | Output | Uncached input |");
    console.log("|---|---|---|---|---|---|---|---|---|");
    // Steps by number and letter (2, 2b, 10); a branch without a number comes last.
    const order = step => Number.parseInt(step, 10) || Number.MAX_SAFE_INTEGER;
    const byName = (a, b) => a.localeCompare(b);
    for (const step of [...steps.keys()].sort((a, b) => order(a) - order(b) || byName(a, b))) {
        const { all, kinds } = steps.get(step);
        console.log(row(step, "**total**", all));
        for (const kind of [...kinds.keys()].sort((a, b) => (b === "main") - (a === "main") || byName(a, b))) console.log(row(step, kind, kinds.get(kind)));
    }
    console.log(row("**total**", "", stage));
    console.log(`\n${notes}`);
}

// The sessions of a stage that have a transcript and no line in the log, by the first 8 characters of their ID. A
// transcript that does not name the stage's branches is not parsed.
function notLogged(prefix, lines) {
    if (!existsSync(projectDir)) return [];
    return readdirSync(projectDir).filter(f => f.endsWith(".jsonl") && !lines.has(basename(f, ".jsonl"))).sort().filter(f => {
        const file = join(projectDir, f);
        try { return readFileSync(file, "utf8").includes(prefix) && analyse(file).branch.startsWith(prefix); } catch { return false; }
    }).map(f => basename(f, ".jsonl").slice(0, 8));
}

// A line without a branch or a cost, or with an unknown cost (a price may have been added since): from the transcript,
// if it is still there and can be read, otherwise the line as it is.
function measureAgain(record) {
    const file = join(projectDir, `${record.session}.jsonl`);
    if (!existsSync(file)) return record;
    try {
        const measured = measure(file);
        return measured.total.turns > 0 ? measured : record;
    } catch { return record; }
}

function tally() { return { sessions: new Set(), turns: 0, costs: [] }; }

function add(target, session, agent) {
    target.sessions.add(session);
    target.turns += agent.turns;
    target.costs.push(agent.cost);
}

function row(step, kind, { sessions, turns, costs }) {
    const cost = addCosts(costs);
    const share = key => cost === "unknown" || cost.total === 0 ? "-" : `${Math.round(cost[key] * 100 / cost.total)} %`;
    const cells = [step, kind, sessions.size, cost === "unknown" ? cost : cost.total.toFixed(2), turns, share("cacheWrite"), share("cacheRead"), share("output"), share("input")];
    return `|${cells.map(cell => cell === "" ? " " : ` ${cell} `).join("|")}|`;
}

// One turn is one assistant message; a message is logged once per content block, so count each ID once.
function analyse(file) {
    const turns = new Map();
    let agentCtx = null, from = "", to = "";
    for (const o of readJsonl(file)) {
        if (o.timestamp) { from ||= o.timestamp; to = o.timestamp; }
        const m = o.message;
        if (!m || m.role !== "assistant" || !m.usage || !m.id) continue;
        turns.set(m.id, { ...m, branch: o.gitBranch });
        const delegates = Array.isArray(m.content) && m.content.some(c => c.type === "tool_use" && (c.name === "Agent" || c.name === "Task"));
        if (delegates && agentCtx === null) agentCtx = context(m.usage);
    }
    const t = { model: "", turns: 0, firstCtx: 0, agentCtx, peakCtx: 0, input: 0, cacheWrite: 0, cacheRead: 0, output: 0, from, to };
    const amounts = { input: 0, cacheWrite: 0, cacheRead: 0, output: 0 }, branches = new Map();
    let known = true;
    for (const m of turns.values()) {
        const u = m.usage;
        if (t.turns === 0) { t.firstCtx = context(u); t.model = m.model; }
        t.turns++;
        t.input += u.input_tokens ?? 0;
        t.cacheWrite += u.cache_creation_input_tokens ?? 0;
        t.cacheRead += u.cache_read_input_tokens ?? 0;
        t.output += u.output_tokens ?? 0;
        t.peakCtx = Math.max(t.peakCtx, context(u));
        const cost = turnCost(m.model, u);
        if (cost) for (const kind of costKinds) amounts[kind] += cost[kind];
        else known = false;
        // "HEAD" is a detached checkout, not a branch.
        if (m.branch && m.branch !== "main" && m.branch !== "HEAD") branches.set(m.branch, (branches.get(m.branch) ?? 0) + 1);
    }
    t.cost = known ? addCosts([{ ...amounts, total: costKinds.reduce((s, kind) => s + amounts[kind], 0) }]) : "unknown";
    // The branch other than main with the most turns; of equals the first one.
    t.branch = [...branches].sort((a, b) => b[1] - a[1])[0]?.[0] ?? "main";
    return t;
}

// The USD amounts of one turn, or null when they cannot be known.
function turnCost(model, u) {
    const input = u.input_tokens ?? 0, written = u.cache_creation_input_tokens ?? 0, read = u.cache_read_input_tokens ?? 0, output = u.output_tokens ?? 0;
    if (input + written + read + output === 0) return { input: 0, cacheWrite: 0, cacheRead: 0, output: 0 };
    const name = String(model).replace(/-\d{8}$/, "");
    const long = longPrompt[name];
    const price = long && context(u) > long.over ? long.price : prices[name];
    const short = u.cache_creation?.ephemeral_5m_input_tokens ?? 0, hour = u.cache_creation?.ephemeral_1h_input_tokens ?? 0;
    if (!price || u.speed !== "standard" || short + hour !== written) return null;
    const [inputPrice, shortPrice, hourPrice, readPrice, outputPrice] = price;
    return { input: input * inputPrice / 1e6, cacheWrite: (short * shortPrice + hour * hourPrice) / 1e6, cacheRead: read * readPrice / 1e6, output: output * outputPrice / 1e6 };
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
