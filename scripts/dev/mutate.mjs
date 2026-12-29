// Hand mutations (skill finish-step, item 2): breaks the code of src/ or tests/ one mutation at a time and checks that a test
// fails. It never changes the repository: it copies the working tree, uncommitted changes included, to a folder
// under the system's temp folder, and mutates, builds and tests only there. The copy is kept, so that the next run
// builds incrementally; every run brings it in line again, which also repairs what a killed run left mutated.
//
//   node scripts/dev/mutate.mjs <list.json> [--clean] [--timeout <minutes>]
//
// The list, outside the repository (the result is written beside it, as <list>.result.json):
//   [ { "name": "the limit is not checked", "file": "src/...cs", "old": "a > b", "new": "a >= b",
//       "tests": [ "tests/FinTrack.Budget.Domain.Tests",
//                  { "project": "tests/FinTrack.Web.Tests", "filter": ["--filter-class", "*Goal*"] } ] } ]
// "edits": [ { "file", "old", "new" } ] takes the place of "file", "old" and "new" for several replacements.
// Each "old" must match exactly once. The tests run in the given order until one catches the mutation.
// --clean removes the copy first (alone: only that). --timeout is for each build and each test run (default 10).
// A run that takes over from a killed one first stops the processes that still run from a file inside the copy, and
// the dotnet call that was going on, whose build could still write a mutated output into the copy. What is left of a
// call that has itself ended (on Windows the usual case) is not stopped but waited for, up to a minute; then the run
// refuses.
//
// Exit code: 0 every mutation was caught, 1 one or more was not, 2 it could not run (wrong list, a test that does
// not pass without a mutation, another run, Ctrl+C). Test: .claude/hooks/test-mutate.mjs. No npm package.

import { execFileSync, spawn } from "node:child_process";
import { createHash } from "node:crypto";
import { closeSync, existsSync, mkdirSync, openSync, readdirSync, readFileSync, readlinkSync, realpathSync, rmSync, statSync, utimesSync, writeFileSync } from "node:fs";
import { tmpdir, uptime } from "node:os";
import { basename, dirname, isAbsolute, join, relative, resolve, sep } from "node:path";
import { createServer } from "node:net";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const key = createHash("sha256").update(process.platform === "win32" ? repoRoot.toLowerCase() : repoRoot).digest("hex").slice(0, 12);
const home = join(tmpdir(), "fintrack-mutate");
const work = join(home, key), copy = join(work, "tree"), logs = join(work, "logs"), lockFile = join(home, `${key}.lock`);
// The dotnet call that is going on, beside the lock and not in `work`, which --clean removes.
const callFile = join(home, `${key}.call.json`);
// Windows notes a process's creation on a clock that moves in steps of up to 16 ms, so it can lie a step outside the
// two readings of the clock around spawn(). No ID is freed and given out again within this.
const tolerance = 100;
// The self-test puts a script in place of dotnet.
const dotnet = process.env.FINTRACK_DOTNET_SCRIPT ? [process.execPath, process.env.FINTRACK_DOTNET_SCRIPT] : ["dotnet"];
// A mutant may leave a member or a using unused, which the code-style rules would turn into an error. The baseline
// is built the same way. No build server stays behind: it would hold files of the copy, and killing a run's process
// tree would kill a server that a build in the repository may be using.
const buildProperties = ["-p:EnforceCodeStyleInBuild=false", "-p:TreatWarningsAsErrors=false", "-p:UseSharedCompilation=false"];
const environment = { ...process.env, DOTNET_CLI_UI_LANGUAGE: "en", DOTNET_CLI_USE_MSBUILD_SERVER: "false", MSBUILDDISABLENODEREUSE: "1" };

let running = null, mutated = null, interrupted = false, lastStamp = 0, resultFile = null, report = null;

class Refusal extends Error { }

const options = parseArguments(process.argv.slice(2));
for (const signal of ["SIGINT", "SIGTERM", "SIGBREAK"]) process.on(signal, interrupt);
let locked = false;
try {
    await lock();
    locked = true;
    if (options.clean) rmSync(work, { recursive: true, force: true, maxRetries: 5 });
    process.exitCode = options.list ? await main() : 0;
} catch (error) {
    console.error(`mutate: ${error instanceof Refusal ? error.message : error.stack}`);
    save("could not run");
    process.exitCode = 2;
} finally {
    restore();
    if (locked) rmSync(lockFile, { force: true });
}

async function main() {
    resultFile = options.list.replace(/\.json$/i, "") + ".result.json";
    rmSync(resultFile, { force: true }); // before the list is checked: an old result must not pass for this run's
    const list = readList(options.list);
    const started = Date.now();
    const files = sync();
    const mutations = check(list, files);
    rmSync(logs, { recursive: true, force: true, maxRetries: 5 });
    mkdirSync(logs, { recursive: true });
    report = { status: "running", started: new Date(started).toISOString(), repository: repoRoot, copy, baseline: [], mutations: [] };

    const baseline = await runBaseline(mutations);
    for (const [index, mutation] of mutations.entries()) {
        const result = await runMutation(mutation, index, baseline);
        if (interrupted) break;
        report.mutations.push(result);
        save("running");
        console.log(`[${index + 1}/${mutations.length}] ${mutation.name}: ${describe(result)} (${result.seconds} s)${result.outcome === "caught" ? "" : `\n    log: ${result.log}`}`);
    }
    if (interrupted) throw new Refusal("interrupted.");

    const counts = ["caught", "survived", "not compiled", "timed out", "no result"]
        .map(outcome => [report.mutations.filter(m => m.outcome === outcome).length, outcome]).filter(([count]) => count);
    report.summary = `${mutations.length} mutation${mutations.length === 1 ? "" : "s"}, each applied alone: ${counts.map(([count, outcome]) => `${count} ${outcome}`).join(", ")}`;
    report.seconds = since(started);
    save("complete");
    console.log(`\n${report.summary} (${report.seconds} s)\nresult: ${resultFile}`);
    return report.mutations.every(m => m.outcome === "caught") ? 0 : 1;
}

// ---- The copy ----

// The files git knows or would add, so an ignored file (local.settings.json) is never copied. Only files that an
// earlier run copied are ever removed; what a build left in the copy stays.
function sync() {
    const listed = execFileSync("git", ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], { cwd: repoRoot, encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
    const files = [...new Set(listed.split("\0"))].filter(file => file && isFile(join(repoRoot, file)));
    const manifest = join(work, "manifest.json");
    const before = existsSync(manifest) ? JSON.parse(readFileSync(manifest, "utf8")) : [];
    mkdirSync(copy, { recursive: true });
    // Both lists first: a run that is killed here still knows every file it may have copied.
    writeFileSync(manifest, JSON.stringify([...new Set([...before, ...files])]));
    const now = new Set(files);
    let removed = 0, changed = 0;
    for (const file of before) if (!now.has(file) && existsSync(join(copy, file))) { rmSync(join(copy, file), { force: true }); removed++; }
    for (const file of files) {
        const target = join(copy, file), content = readFileSync(join(repoRoot, file));
        if (isFile(target) && readFileSync(target).equals(content)) continue;
        mkdirSync(dirname(target), { recursive: true });
        write(target, content);
        changed++;
    }
    writeFileSync(manifest, JSON.stringify(files));
    console.log(`copy: ${files.length} files, ${changed} written, ${removed} removed, in ${copy}`);
    return now;
}

// MSBuild compiles again only what is newer than its output. So every write gets a write time of its own, now or
// later and after the one before: never the time of the file it came from (a plain file copy would keep that).
function write(path, content) {
    writeFileSync(path, content);
    lastStamp = Math.max(Date.now() + 1, lastStamp + 1);
    utimesSync(path, new Date(), new Date(lastStamp));
    if (statSync(path).mtimeMs < lastStamp - 1) throw new Error(`the write time of ${path} could not be set.`);
}

function restore() {
    if (!mutated) return;
    for (const [path, content] of mutated) write(path, content);
    mutated = null;
}

// ---- The list ----

function readList(path) {
    let list;
    try {
        list = JSON.parse(readFileSync(path, "utf8").replace(/^\uFEFF/, ""));
    } catch (error) {
        throw new Refusal(`the list cannot be read: ${error.message}`);
    }
    if (!Array.isArray(list) || list.length === 0) throw new Refusal("the list is not an array with at least one mutation.");
    return list;
}

// Everything that is wrong with the list, at once, before anything is built.
function check(list, files) {
    const problems = [], names = new Set();
    const mutations = list.map((entry, index) => {
        const name = typeof entry?.name === "string" && entry.name.trim() ? entry.name : null;
        const label = name ?? `mutation ${index + 1}`, wrong = problem => problems.push(`${label}: ${problem}`);
        if (!name) wrong("it has no name");
        else if (names.has(name)) wrong("the name is used twice");
        names.add(name);

        const edits = Array.isArray(entry?.edits) ? entry.edits : [{ file: entry?.file, old: entry?.old, new: entry?.new }];
        const texts = new Map();
        if (edits.length === 0) wrong("it has no edit");
        for (const edit of edits) {
            if (![edit?.file, edit?.old, edit?.new].every(value => typeof value === "string") || !edit.old) { wrong("an edit needs \"file\", \"old\" (not empty) and \"new\""); continue; }
            const file = inRepository(edit.file);
            if (file === null || !/^(?:src|tests)\//.test(file)) { wrong(`${edit.file} is not a file under src/ or tests/ of the repository`); continue; }
            if (!files.has(file)) { wrong(`${file} is not a file that git lists`); continue; }
            const text = texts.get(file) ?? readFileSync(join(copy, file), "utf8");
            const matches = text.split(edit.old).length - 1;
            if (matches !== 1) { wrong(`"old" matches ${matches} times in ${file}, not once`); continue; }
            if (edit.new === edit.old) { wrong(`"new" is the same as "old" (${file})`); continue; }
            const at = text.indexOf(edit.old);
            texts.set(file, text.slice(0, at) + edit.new + text.slice(at + edit.old.length));
        }

        if (!Array.isArray(entry?.tests) || entry.tests.length === 0) wrong("it names no tests");
        const tests = (Array.isArray(entry?.tests) ? entry.tests : []).map(test => {
            const given = typeof test === "string" ? test : test?.project, filter = test?.filter ?? [];
            const project = typeof given === "string" ? inRepository(given) : null;
            if (project === null || !isProject(join(copy, project), files, project)) wrong(`there is no test project ${given}`);
            if (!Array.isArray(filter) || !filter.every(value => typeof value === "string")) wrong("\"filter\" is a list of arguments, such as [\"--filter-class\", \"*Goal*\"]");
            return { project, filter };
        });
        return { name, texts, tests };
    });
    if (problems.length) throw new Refusal(`the list has ${problems.length} problem${problems.length === 1 ? "" : "s"}; nothing was built.\n  ${problems.join("\n  ")}`);
    return mutations;
}

// The path from the repository's root with forward slashes, or null for a path that leaves it.
function inRepository(path) {
    const inside = relative(repoRoot, resolve(repoRoot, path));
    return inside === ".." || inside.startsWith(`..${sep}`) || isAbsolute(inside) ? null : inside.split(sep).join("/");
}

// A project file, or a folder with exactly one.
function isProject(path, files, name) {
    if (name.endsWith("proj")) return files.has(name);
    return existsSync(path) && statSync(path).isDirectory() && readdirSync(path).filter(file => file.endsWith("proj")).length === 1;
}

// ---- Running ----

function runKey({ project, filter }) {
    return JSON.stringify([project, filter]);
}

function testName({ project, filter }) {
    return [project, ...filter].join(" ");
}

// Each test once without a mutation: it must pass and run something, or "caught" would mean nothing.
async function runBaseline(mutations) {
    const tests = new Map(mutations.flatMap(m => m.tests).map(test => [runKey(test), test]));
    const counts = new Map(), failures = [];
    for (const [index, [id, test]] of [...tests].entries()) {
        const log = join(logs, `baseline-${index + 1}.log`);
        const result = await runTest(test, log, 1);
        if (interrupted) throw new Refusal("interrupted.");
        report.baseline.push({ ...result, log });
        console.log(`baseline ${testName(test)}: ${result.outcome === "survived" ? `${result.ran} tests passed` : "does not pass"} (${result.seconds} s)`);
        if (result.outcome === "survived") counts.set(id, result.ran);
        else failures.push(`${testName(test)}: ${result.outcome === "caught" ? `${result.failed} tests fail` : result.detail || result.outcome}; log: ${log}`);
    }
    if (failures.length) throw new Refusal(`without a mutation these tests do not pass, so nothing was mutated.\n  ${failures.join("\n  ")}`);
    return counts;
}

async function runMutation(mutation, index, baseline) {
    const started = Date.now();
    const log = join(logs, `${index + 1}-${mutation.name.replace(/[^A-Za-z0-9]+/g, "-").slice(0, 40)}.log`);
    const runs = [];
    const paths = [...mutation.texts.keys()].map(file => [join(copy, file), file]);
    try {
        mutated = paths.map(([path]) => [path, readFileSync(path)]);
        for (const [path, file] of paths) write(path, mutation.texts.get(file));
        for (const test of mutation.tests) {
            runs.push(await runTest(test, log, baseline.get(runKey(test))));
            // After "no result" a later project may still catch it.
            if (interrupted || !["survived", "no result"].includes(runs.at(-1).outcome)) break;
        }
    } finally {
        restore();
    }
    const last = runs.at(-1);
    const outcome = !["survived", "no result"].includes(last.outcome) ? last.outcome : runs.some(run => run.outcome === "no result") ? "no result" : "survived";
    return { name: mutation.name, outcome, files: paths.map(([, file]) => file), tests: mutation.tests, runs, seconds: since(started), log };
}

// Builds a test project and runs it. "survived" means: it built, ran at least `expected` tests and none failed.
async function runTest(test, log, expected) {
    const started = Date.now();
    const done = (outcome, more = {}) => ({ project: test.project, filter: test.filter, outcome, ...more, seconds: since(started) });
    const build = await execute(["build", test.project, ...buildProperties, "-nodeReuse:false", "-v", "q"], log);
    if (build.timedOut) return done("timed out", { detail: "the build did not end" });
    if (build.code !== 0) {
        // Without the copy's path and MSBuild's project in brackets.
        const lines = build.output.split("\n").map(line => line.replaceAll(copy + sep, "").replaceAll(`${copy}/`, "").replace(/ \[[^\]]*proj\]/, "").trim()).filter(Boolean);
        const errors = [...new Set(lines.filter(line => /\berror\b/i.test(line) && !/^\d+ Error/.test(line)))];
        return done("not compiled", { errors: (errors.length ? errors : lines.slice(-3)).slice(0, 3) });
    }

    const run = await execute(["test", "--project", test.project, "--no-build", ...buildProperties, ...test.filter], log);
    if (run.timedOut) return done("timed out", { detail: "the tests did not end" });
    const count = name => { const found = [...run.output.matchAll(new RegExp(`^\\s*${name}: (\\d+)\\s*$`, "gm"))].at(-1); return found ? Number(found[1]) : null; };
    const total = count("total"), failed = count("failed") ?? 0, ran = total === null ? null : total - (count("skipped") ?? 0);
    const names = [...new Set([...run.output.matchAll(/^failed (.+?)(?: \([\d .hms]+\))?\s*$/gm)].map(match => match[1]))];
    const counted = { total, ran, failed, exit: run.code, names };
    if (total === null) return done("no result", { ...counted, detail: `the run ended without a test total, exit ${run.code}` });
    if (failed > 0 && run.code !== 0) return done("caught", counted);
    if (run.code !== 0) return done("no result", { ...counted, detail: `exit ${run.code} without a failed test` });
    if (failed > 0) return done("no result", { ...counted, detail: `${failed} failed tests, but exit 0` });
    if (ran < 1) return done("no result", { ...counted, detail: "no test ran" });
    if (ran < expected) return done("no result", { ...counted, detail: `${ran} tests ran, ${expected} without a mutation` });
    return done("survived", counted);
}

// One dotnet call in the copy, its output appended to the log.
async function execute(args, log) {
    if (interrupted) return { code: null, output: "", timedOut: false };
    const [program, ...first] = dotnet;
    writeFileSync(log, `\n> dotnet ${args.join(" ")}\n`, { flag: "a" });
    const from = statSync(log).size, out = openSync(log, "a");
    let timedOut = false, timer;
    try {
        const code = await new Promise((done, failed) => {
            const before = Date.now();
            // Its own process group outside Windows, so that the whole tree can be killed.
            running = spawn(program, [...first, ...args], { cwd: copy, env: environment, stdio: ["ignore", out, out], detached: process.platform !== "win32" });
            record(running.pid, args[0], before, Date.now());
            timer = setTimeout(() => { timedOut = true; kill(); }, options.timeout * 60000);
            running.on("error", error => failed(new Refusal(`dotnet could not be started: ${error.message}`)));
            running.on("exit", done);
        });
        const output = readFileSync(log).subarray(from).toString("utf8").replace(/\x1b\[[0-9;]*m/g, "").replace(/\r/g, "");
        return { code, output, timedOut };
    } finally {
        clearTimeout(timer);
        closeSync(out);
        running = null;
        rmSync(callFile, { force: true });
    }
}

function kill() {
    if (running?.pid) killTree(running.pid);
}

function killTree(pid) {
    try {
        if (process.platform === "win32") execFileSync("taskkill", ["/pid", String(pid), "/t", "/f"], { stdio: "ignore" });
        else process.kill(-pid, "SIGKILL");
    } catch { /* it has just ended */ }
}

// An ID alone does not name a process, because it is given out again. So the start is noted too: on Linux the ticks
// since this boot, on Windows the clock around spawn(), which asks the system nothing and so costs no process.
function record(pid, command, before, after) {
    if (!pid) return;
    const start = process.platform === "win32" ? { from: before, to: after } : { start: procStat(pid)?.start, boot: bootId() };
    writeFileSync(callFile, JSON.stringify({ pid, command, ...start }));
}

// The run that is going on ends; the finally blocks restore the copy and remove the lock.
function interrupt() {
    interrupted = true;
    kill();
}

// ---- Output ----

function describe({ outcome, runs }) {
    const last = runs.at(-1);
    // Class and method only; the result file has the full names.
    const shown = names => {
        const short = [...new Set(names.map(name => name.replace(/\(.*/, "").split(".").slice(-2).join(".")))];
        return short.slice(0, 5).join(", ") + (short.length > 5 ? ", ..." : "");
    };
    switch (outcome) {
        case "caught": return `caught: ${last.failed} failed in ${testName(last)}: ${shown(last.names)}`;
        case "survived": return `survived: ${runs.map(run => `${run.ran} passed in ${testName(run)}`).join(", ")}`;
        case "not compiled": return `not compiled: ${last.errors.join(" | ")}`;
        default: {
            const run = runs.findLast(r => r.outcome === outcome);
            return `${outcome}: ${run.detail} (${testName(run)})`;
        }
    }
}

function save(status) {
    if (!report || !resultFile) return;
    report.status = interrupted ? "interrupted" : status;
    writeFileSync(resultFile, JSON.stringify(report, null, 2) + "\n");
}

// ---- Helpers ----

// One run at a time uses the copy. The system holds the lock, not a file: a named pipe on Windows, an abstract
// socket on Linux. Only one process can have the name, and it is free again as soon as that process is gone,
// however it ended. The lock file only says who has it; one that is there already is left from a killed run.
async function lock() {
    mkdirSync(home, { recursive: true });
    const name = `fintrack-mutate-${createHash("sha256").update(process.platform === "win32" ? work.toLowerCase() : work).digest("hex").slice(0, 16)}`;
    const server = createServer(socket => socket.destroy());
    try {
        await new Promise((done, failed) => {
            server.once("error", failed);
            server.listen(process.platform === "win32" ? `\\\\.\\pipe\\${name}` : `\0${name}`, done);
        });
    } catch (error) {
        if (error.code !== "EADDRINUSE") throw error;
        const owner = isFile(lockFile) ? ` (process ${readFileSync(lockFile, "utf8")})` : "";
        throw new Refusal(`another run${owner} uses the copy; wait for it.`);
    }
    server.unref();
    const left = existsSync(lockFile);
    writeFileSync(lockFile, String(process.pid));
    // In this order: a test program of the copy is stopped at once, and not waited for as part of the dotnet call.
    if (left) stopLeftovers();
    await stopCall();
}

// A run that was killed can leave a test process running, which holds files of the copy. Only a process whose
// executable lies inside this copy is stopped.
function stopLeftovers() {
    let left = inCopy();
    for (const { pid, path } of left) {
        console.log(`stopping process ${pid}, left over from a killed run: ${path}`);
        try { process.kill(pid, "SIGKILL"); } catch { /* gone, or not ours to stop: the next look tells */ }
    }
    for (let attempt = 0; left.length && attempt < 10; attempt++) {
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 200);
        left = inCopy();
    }
    if (left.length) throw new Refusal(`these processes run from the copy and could not be stopped: ${left.map(p => `${p.pid} ${p.path}`).join(", ")}`);
}

// The dotnet call of a killed run. If the recorded process still runs, its tree is stopped. On Windows node takes
// its direct child with it when it dies, but not what that child started, such as a compiler. Those can no longer be
// told apart for certain from strangers, so they are not stopped, only waited for.
async function stopCall() {
    const call = recorded();
    if (call) {
        let { own, left } = ofCall(call);
        const ids = () => left.map(p => p.pid).join(", ");
        if (own) {
            console.log(`stopping process ${call.pid}, left over from a killed run: dotnet ${call.command}`);
            killTree(call.pid);
        } else if (left.length) console.log(`waiting for processes of a killed run's dotnet ${call.command} to end: ${ids()}`);
        for (const end = Date.now() + 60000; left.length;) {
            if (Date.now() > end) throw new Refusal(`these processes may belong to a killed run's dotnet ${call.command} and could write into the copy: ${ids()}. Stop them or wait for them; if they are not its own, delete ${callFile}.`);
            await new Promise(done => setTimeout(done, 200));
            if (interrupted) throw new Refusal("interrupted.");
            left = ofCall(call).left;
        }
    }
    rmSync(callFile, { force: true });
}

// null for no record and for one that is broken or half written: then nothing is stopped.
function recorded() {
    try {
        const call = JSON.parse(readFileSync(callFile, "utf8"));
        // Nothing of a call from before the last boot runs still, but its ID may by now be a stranger's parent ID. The
        // margin is for a clock that was set since.
        const whole = process.platform === "win32"
            ? Number.isFinite(call.from) && Number.isFinite(call.to) && call.to >= Date.now() - uptime() * 1000 - 10000
            : typeof call.start === "string" && call.boot === bootId();
        return Number.isInteger(call.pid) && call.pid > 1 && whole ? call : null;
    } catch {
        return null;
    }
}

// What still runs of a recorded call, and whether the recorded process itself does (`own`).
function ofCall(call) {
    const all = processes().filter(p => p.pid !== process.pid);
    const root = all.find(p => p.pid === call.pid), windows = process.platform === "win32";
    const own = root !== undefined && (windows ? root.start >= call.from - tolerance && root.start <= call.to + tolerance : root.start === call.start);
    if (!windows) {
        // The call leads a process group, and Linux gives no ID out while a group has it. So if another process has
        // the ID now, the group is gone.
        const group = root && !own ? [] : all.filter(p => p.group === call.pid && Number(p.start) >= Number(call.start));
        return { own, left: group };
    }
    // Windows keeps the ID of a parent that is gone. What was created after another process took the ID is not ours.
    const children = (parent, from, until) => all.filter(p => p.parent === parent && p.start >= from && p.start < until);
    const tree = children(call.pid, call.from - tolerance, root && !own ? root.start : Infinity);
    for (const p of tree) tree.push(...children(p.pid, p.start, Infinity).filter(child => !tree.includes(child)));
    return { own, left: own ? [root, ...tree] : tree };
}

// The processes started from a file inside the copy.
function inCopy() {
    if (!existsSync(copy)) return [];
    const exact = path => process.platform === "win32" ? path.toLowerCase() : path;
    // As the system names it: no short names, no links.
    const folder = exact(realpathSync.native(copy) + sep);
    return processes().filter(({ pid, path }) => pid !== process.pid && exact(path).startsWith(folder));
}

// Every process that runs; `path` is empty where the executable cannot be read.
function processes() {
    if (process.platform !== "win32") {
        return readdirSync("/proc").filter(name => /^\d+$/.test(name)).flatMap(name => {
            const stat = procStat(name);
            if (!stat) return [];
            let path = "";
            try { path = readlinkSync(`/proc/${name}/exe`); } catch { /* not ours to see */ }
            return [{ pid: Number(name), path, ...stat }];
        });
    }
    // The creation time as Unix milliseconds, so that neither the culture nor the time zone takes part.
    const created = "@{n='Created';e={if ($_.CreationDate) { [DateTimeOffset]::new($_.CreationDate.ToUniversalTime()).ToUnixTimeMilliseconds() }}}";
    const query = `[Console]::OutputEncoding = [Text.Encoding]::UTF8; Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, ExecutablePath, ${created} | ConvertTo-Json -Compress`;
    const found = JSON.parse(execFileSync("powershell", ["-NoProfile", "-NonInteractive", "-Command", query], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 }));
    return found.map(p => ({ pid: p.ProcessId, parent: p.ParentProcessId, path: p.ExecutablePath ?? "", start: p.Created }));
}

// Process group and start time (ticks since boot) of a process on Linux, or null for one that has ended, a zombie
// included. The name in parentheses may hold spaces and brackets, so the fields are counted after the last ")".
function procStat(pid) {
    try {
        const text = readFileSync(`/proc/${pid}/stat`, "utf8");
        const fields = text.slice(text.lastIndexOf(")") + 2).split(" ");
        return fields[0] === "Z" ? null : { group: Number(fields[2]), start: fields[19] };
    } catch {
        return null;
    }
}

function bootId() {
    return readFileSync("/proc/sys/kernel/random/boot_id", "utf8").trim();
}

function isFile(path) {
    return statSync(path, { throwIfNoEntry: false })?.isFile() ?? false;
}

function since(start) {
    return Math.round((Date.now() - start) / 100) / 10;
}

function parseArguments(args) {
    const usage = problem => {
        console.error(`mutate: ${problem}\nusage: node scripts/dev/mutate.mjs <list.json> [--clean] [--timeout <minutes>]`);
        process.exit(2);
    };
    const found = { list: null, clean: false, timeout: 10 };
    for (let i = 0; i < args.length; i++) {
        if (args[i] === "--clean") found.clean = true;
        else if (args[i] === "--timeout") {
            found.timeout = Number(args[++i]);
            if (!(found.timeout > 0)) usage("--timeout takes a number of minutes.");
        } else if (args[i].startsWith("-") || found.list) usage(`unknown argument ${args[i]}.`);
        else found.list = resolve(args[i]);
    }
    if (!found.list && !found.clean) usage("name the list of mutations.");
    // The result is written beside the list, and a run leaves the repository as it was.
    if (found.list && inRepository(found.list) !== null) usage(`put ${basename(found.list)} outside the repository.`);
    return found;
}
