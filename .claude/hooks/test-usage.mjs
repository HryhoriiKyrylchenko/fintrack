// Self-test of the cost record, a section of test-gate.mjs: the skill token-usage's script (prices, branch, the table
// of a stage) and the SessionEnd hook session-usage.mjs. Transcripts and logs are invented and live in the throwaway
// repository; HOME and USERPROFILE point into it, so nothing reads or writes the real ~/.claude or .claude/metrics.
// The expected costs are worked out by hand from the published prices, never with the script's table.

import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const hooks = dirname(fileURLToPath(import.meta.url));
const skill = ".claude/skills/token-usage/scripts/token-usage.mjs";

export function tokenUsage(repo, check) {
    mkdirSync(dirname(join(repo, skill)), { recursive: true });
    copyFileSync(resolve(hooks, "..", "..", skill), join(repo, skill));
    copyFileSync(join(hooks, "session-usage.mjs"), join(repo, ".claude/hooks/session-usage.mjs"));
    const env = { ...process.env, HOME: join(repo, "home"), USERPROFILE: join(repo, "home") };
    const node = (...args) => spawnSync(process.execPath, args, { cwd: repo, encoding: "utf8", env });
    const usage = (...args) => node(join(repo, skill), ...args);

    let next = 0;
    const turn = ({ model = "claude-opus-5-5", branch = "stage-9/01-x", speed = "standard", input = 0, w5 = 0, w1 = 0, read = 0, out = 0, split = true, written = w5 + w1, id = `m${++next}` } = {}) =>
        JSON.stringify({
            timestamp: "2030-01-01T10:00:00.000Z", gitBranch: branch,
            message: {
                id, role: "assistant", model, content: [],
                usage: { input_tokens: input, cache_creation_input_tokens: written, cache_read_input_tokens: read, output_tokens: out, speed, ...(split ? { cache_creation: { ephemeral_5m_input_tokens: w5, ephemeral_1h_input_tokens: w1 } } : {}) },
            },
        });
    // A transcript with its subagents, each [agent type, turns]; returns the path of the main session's file.
    const transcript = (path, main, agents = []) => {
        write(repo, `${path}.jsonl`, main.join("\n") + "\n{\"cut");
        agents.forEach(([agentType, turns], i) => {
            write(repo, `${path}/subagents/a${i}.jsonl`, turns.join("\n") + "\n");
            write(repo, `${path}/subagents/a${i}.meta.json`, JSON.stringify({ agentType }));
        });
        return join(repo, `${path}.jsonl`);
    };
    const json = file => {
        const result = usage("--session", file, "--json");
        return result.status === 0 ? JSON.parse(result.stdout) : { agents: [], total: {}, error: result.stderr };
    };
    const money = (input, cacheWrite, cacheRead, output, total) => ({ input, cacheWrite, cacheRead, output, total });
    const same = (name, actual, expected) =>
        check(`token-usage: ${name}`, JSON.stringify(actual) === JSON.stringify(expected), `${JSON.stringify(actual)}, expected ${JSON.stringify(expected)}`);

    // ---- The cost of a session ----

    const first = turn({ input: 1000, w5: 20000, w1: 30000, read: 400000, out: 5000 });
    const known = transcript("t/known", [
        first, first, // logged once per content block
        turn({ model: "claude-sonnet-5-6", input: 2000, w5: 10000, read: 100000, out: 1000 }),
        turn({ model: "<synthetic>", speed: null }),
    ], [
        ["ledger", [
            turn({ model: "claude-haiku-5-5", w5: 40000, read: 50000, out: 10000 }),
            turn({ model: "claude-haiku-5-5", input: 1000, w1: 60000, read: 50000, out: 2000 }),
            turn({ model: "claude-haiku-5-5", read: 100000 }),
        ]],
        ["tester", [turn({ model: "claude-haiku-4-5-20251001", input: 100000, out: 1000 })]],
    ]);
    const record = json(known);
    const cost = name => record.agents.find(a => a.agent === name)?.cost;
    same("both cache lifetimes, a second model, a message logged twice and a synthetic turn", cost("main"), money(0.008, 0.365, 0.09, 0.11, 0.573));
    same("Haiku below, at and over 100,000 tokens of prompt", cost("ledger"), money(0.0005, 0.065, 0.004, 0.01, 0.0795));
    same("a model ID with a date", cost("tester"), money(0.1, 0, 0, 0.005, 0.105));
    same("the total of the agents", record.total.cost, money(0.1085, 0.43, 0.094, 0.125, 0.7575));

    // Each kind of each model, [input, cache write 5 minutes, cache write 1 hour, cache read, output]: the USD for a
    // million tokens of that kind (Haiku 5.5 at its higher prices, then 10,000 tokens at its lower ones). The one-hour
    // write has an agent of its own, so that the two lifetimes are told apart.
    const prices = [
        ["claude-fable-5-2", 1e6, [8, 10, 16, 0.2, 40]],
        ["claude-fable-5-1", 1e6, [10, 12.5, 20, 0.25, 50]],
        ["claude-opus-5-6", 1e6, [4, 5, 8, 0.2, 20]],
        ["claude-opus-5-5", 1e6, [4, 5, 8, 0.2, 20]],
        ["claude-opus-5", 1e6, [5, 6.25, 10, 0.5, 25]],
        ["claude-opus-4-8", 1e6, [5, 6.25, 10, 0.5, 25]],
        ["claude-sonnet-5-6", 1e6, [2, 2.5, 4, 0.1, 10]],
        ["claude-sonnet-5-5", 1e6, [2, 2.5, 4, 0.1, 10]],
        ["claude-sonnet-5", 1e6, [2, 2.5, 4, 0.2, 10]],
        ["claude-haiku-5-5", 1e6, [0.5, 0.625, 1, 0.05, 2.5]],
        ["claude-haiku-5-5", 1e4, [0.001, 0.00125, 0.002, 0.0001, 0.005]],
        ["claude-haiku-4-5", 1e6, [1, 1.25, 2, 0.1, 5]],
    ];
    const all = transcript("t/prices", [turn()], prices.flatMap(([model, n], i) => [
        [`${i} 5m`, [turn({ model, input: n, w5: n, read: n, out: n })]],
        [`${i} 1h`, [turn({ model, w1: n })]],
    ]));
    const priced = Object.fromEntries(json(all).agents.map(a => [a.agent, a.cost]));
    prices.forEach(([model, n, [input, short, hour, read, output]], i) => {
        const five = priced[`${i} 5m`], one = priced[`${i} 1h`];
        same(`the prices of ${model} for ${n} tokens`, [five?.input, five?.cacheWrite, one?.cacheWrite, five?.cacheRead, five?.output], [input, short, hour, read, output]);
    });

    const mixed = json(transcript("t/mixed", [turn({ out: 100000 })], [["ledger", [turn({ model: "claude-next-9", input: 7, out: 8 })]]]));
    same("an unknown model in one agent only", [mixed.agents[0]?.cost?.total, mixed.agents[1]?.cost, mixed.total.cost], [2, "unknown", "unknown"]);
    same("the tokens of an unknown model are counted", [mixed.total.turns, mixed.total.input, mixed.total.output], [2, 7, 100008]);
    const costOf = (name, ...turns) => json(transcript(`t/${name}`, turns)).total.cost;
    same("another speed is unknown", costOf("fast", turn({ speed: "fast", out: 1 })), "unknown");
    same("a cache write without its lifetime is unknown", costOf("nosplit", turn({ w5: 10, split: false })), "unknown");
    same("a cache write that the lifetimes do not add up to is unknown", costOf("short", turn({ w5: 10, written: 11 })), "unknown");
    same("no cache write needs no lifetime", costOf("nowrite", turn({ out: 100000, split: false })), money(0, 0, 0, 2, 2));
    same("a turn without tokens needs no price", costOf("synthetic", turn({ model: "<synthetic>", speed: null })), money(0, 0, 0, 0, 0));

    // ---- The branch of a session ----

    const on = (branch, count) => Array.from({ length: count }, () => turn({ branch }));
    const repeated = turn({ branch: "stage-9/02-b" });
    const branches = transcript("t/branches", [...on("main", 5), repeated, repeated, repeated, ...on("stage-9/01-x", 2)], [["ledger", on("stage-9/03-c", 9)]]);
    same("the branch other than main with the most turns of the main session", json(branches).branch, "stage-9/01-x");
    same("a session on main only", json(transcript("t/main", on("main", 2))).branch, "main");

    const table = usage("--session", known);
    check("token-usage: the session table shows the cost", /cost \(USD\)/.test(table.stdout) && /^main \|.*\| 0\.57 \|/m.test(table.stdout) && /^TOTAL \|.*\| 0\.76 \|/m.test(table.stdout), table.stdout + table.stderr);
    const removed = usage("--branch", "stage-9/01-x");
    check("token-usage: --branch is gone", removed.status === 1 && /Usage:/.test(removed.stderr) && !/--branch|--markdown/.test(removed.stderr), `exit ${removed.status}. ${removed.stderr}`);

    // ---- The hook's worker ----

    const log = join(repo, ".claude/metrics/sessions.jsonl");
    const lines = () => existsSync(log) ? readFileSync(log, "utf8").split("\n").filter(Boolean) : [];
    const worker = file => node(join(repo, ".claude/hooks/session-usage.mjs"), "--worker", file, "clear");
    worker(known);
    const written = lines().length === 1 ? JSON.parse(lines()[0]) : {};
    check("session-usage: the line holds the cost and the branch", written.total?.cost?.total === 0.7575 && written.branch === "stage-9/01-x" && written.endReason === "clear", lines().join("\n"));
    const badMeta = transcript("t/badmeta", [turn()], [["ledger", [turn()]]]);
    write(repo, "t/badmeta/subagents/a0.meta.json", "{");
    write(repo, "t/garbage.jsonl", "not a transcript\n");
    for (const [name, file] of [["no transcript", join(repo, "t/gone.jsonl")], ["a transcript of garbage", join(repo, "t/garbage.jsonl")], ["broken metadata", badMeta]]) {
        const result = worker(file);
        check(`session-usage: silent with ${name}`, result.status === 0 && result.stdout + result.stderr === "" && lines().length === 1, `exit ${result.status}, ${lines().length} lines. ${result.stdout}${result.stderr}`);
    }

    // ---- The table of a stage ----

    const project = join("home", ".claude", "projects", node("-p", "process.cwd()").stdout.trim().replace(/[^A-Za-z0-9]/g, "-"));
    const agent = (name, turns, input, cacheWrite, cacheRead, output) => ({ agent: name, turns, cost: typeof input === "string" ? input : money(input, cacheWrite, cacheRead, output, input + cacheWrite + cacheRead + output) });
    const line = (session, branch, agents) => ({ session, from: "2030-01-01T10:00:00.000Z", to: "2030-01-01T11:00:00.000Z", branch, agents, total: { cost: agents.some(a => a.cost === "unknown") ? "unknown" : {} } });
    const old = session => ({ session, from: "2029-01-01T10:00:00.000Z", to: "2029-01-01T11:00:00.000Z", agents: [{ agent: "main", turns: 50 }], total: { turns: 50 } });
    const history = [
        line("s1", "stage-9/10-j", [agent("main", 5, 0, 1, 0, 0)]),
        line("s2", "stage-9/02-b", [agent("main", 99, 0, 99, 0, 0)]), // resumed: the next line of s2 counts
        line("s2", "stage-9/02-b", [agent("main", 10, 0.1, 0.5, 0.3, 0.1), agent("tester (Step 2)", 3, 0, 1, 0.5, 0.5), agent("test-writer (old)", 4, 0, 0, 1, 0)]),
        line("s3", "stage-9/02-other", [agent("main", 2, 0, 0, 0, 1)]),
        line("s4", "stage-9/02b-c", [agent("main", 7, 0, 0.5, 0.3, 0.2)]),
        line("s5", "main", [agent("main", 1, 0, 50, 0, 0)]),
        line("s6", "stage-9c/01-x", [agent("main", 1, 0, 60, 0, 0)]),
        old("s7"), // its transcript is there
        old("s8"), // its transcript is gone
        line("s9", "stage-9/10-j", [agent("main", 1, "unknown")]), // priced since: measured again
    ];
    transcript(`${project}/s7`, [turn({ model: "claude-sonnet-5-6", branch: "stage-9/02b-c", out: 100000 })]);
    transcript(`${project}/s9`, [turn({ branch: "stage-9/10-j", out: 100000 })]);
    const save = entries => write(repo, ".claude/metrics/sessions.jsonl", entries.map(entry => JSON.stringify(entry)).join("\n") + "\n{\"cut");
    // Transcripts without a line in the log: one on a branch of the stage, one of another stage, one that only names
    // a branch of the stage, and one of a stage that the log does not have at all.
    const unlogged = () => {
        transcript(`${project}/abcdef0123456789`, [turn({ branch: "stage-9/01-a", out: 100000 })]);
        transcript(`${project}/bbbbbbbb-9c`, [turn({ branch: "stage-9c/01-x", out: 100000 })]);
        transcript(`${project}/cccccccc-main`, [turn({ branch: "main", model: "stage-9/01-a" })]);
        transcript(`${project}/dddddddd-8`, [turn({ branch: "stage-8/01-a" })]);
    };
    const stage = (name, phase, expected, shown, hidden = []) => {
        const { status, stdout, stderr } = usage("--stage", phase);
        const missing = shown.filter(text => !(stdout + stderr).includes(text)), extra = hidden.filter(text => stdout.includes(text));
        check(`token-usage: ${name}`, status === expected && missing.length === 0 && extra.length === 0, `exit ${status}, expected ${expected}; missing: ${missing.join(" / ")}; unwanted: ${extra.join(" / ")}. ${stdout} ${stderr.trim()}`);
        return stdout;
    };
    save(history);
    const out = stage("a stage: per step, per agent and in total", "9", 0, [
        "| 2 | **total** | 2 | 5.00 | 19 | 30 % | 36 % | 32 % | 2 % |",
        "| 2 | main | 2 | 2.00 | 12 | 25 % | 15 % | 55 % | 5 % |",
        "| 2 | tester | 1 | 3.00 | 7 | 33 % | 50 % | 17 % | 0 % |",
        "| 2b | **total** | 2 | 2.00 | 8 | 25 % | 15 % | 60 % | 0 % |",
        "| 10 | **total** | 2 | 3.00 | 6 | 33 % | 0 % | 67 % | 0 % |",
        "| **total** | | 6 | 10.00 | 33 | 30 % | 21 % | 48 % | 1 % |",
        "could not be placed (no branch, and no transcript): 1",
        "Not logged (still open, or the hook failed): 0\n",
    ], ["test-writer", "unknown", "99.00", "50.00", "60.00"]);
    unlogged();
    stage("a session that was never logged is named, and its cost stays out", "9", 0, [
        "Not logged (still open, or the hook failed): 1 (abcdef01)\n",
        "| **total** | | 6 | 10.00 | 33 |",
    ]);
    stage("a stage of which no session is logged", "8", 1, ["No sessions of stage 8", "Not logged (still open, or the hook failed): 1 (dddddddd)"]);
    const order = ["| 2 | **total**", "| 2b | **total**", "| 10 | **total**"].map(row => out.indexOf(row));
    check("token-usage: the steps are in the order of their numbers", order[0] >= 0 && order[0] < order[1] && order[1] < order[2], out);
    save([...history, line("s10", "stage-9/11-k", [agent("main", 2, "unknown"), agent("tester", 1, 0, 1, 0, 0)])]);
    stage("an unknown cost without its transcript stays unknown", "9", 0, [
        "| 11 | **total** | 1 | unknown | 3 | - | - | - | - |",
        "| 11 | main | 1 | unknown | 2 | - | - | - | - |",
        "| 11 | tester | 1 | 1.00 | 1 | 100 % | 0 % | 0 % | 0 % |",
        "| 2 | **total** | 2 | 5.00 |",
        "| **total** | | 7 | unknown | 36 | - | - | - | - |",
    ]);
    stage("a stage without sessions", "7", 1, ["No sessions of stage 7", "Not logged (still open, or the hook failed): 0"]);
    write(repo, ".claude/metrics/sessions.jsonl", "");
    stage("an empty log", "9", 1, ["No sessions of stage 9", "failed): 3 (abcdef01, s7, s9)"]);
}

function write(repo, path, content) {
    mkdirSync(dirname(join(repo, path)), { recursive: true });
    writeFileSync(join(repo, path), content);
}
