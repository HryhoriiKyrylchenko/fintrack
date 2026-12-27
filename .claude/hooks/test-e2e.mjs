// Self-test of the end-to-end scripts in .claude/skills/e2e-run/scripts (needs pwsh): sections of
// test-gate.mjs, which gives each a throwaway folder. The scripts are copied there with other ports, a
// stand-in for scripts/run-local.ps1 (a small server) and one for mongosh on PATH, so no MongoDB, app or
// browser is needed, and nothing of this repository's session is touched.

import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { delimiter, dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const source = resolve(dirname(fileURLToPath(import.meta.url)), "..", "skills", "e2e-run", "scripts");

// What must never be stopped, dropped or written to.
export function e2eRefusals(repo, check) {
    const sandbox = prepare(repo);
    const { run, file, session, calls, writeSession } = sandbox;

    const none = run(["stop"]);
    check("e2e: stop without a session does nothing", none.status === 0 && none.text.includes("nothing to stop") && calls() === "", none.text);

    const app = sleeper(); // stands for a running app; no refusal may end it
    for (const name of ["fintrack", "fintrack_restored_2027-01-10_0900", "Fintrack_e2e_x", "fintrack_e2e_X", "fintrack_e2e_x\n", "admin", ""]) {
        writeSession({ database: name, processId: app.id, processStart: app.start });
        const stopped = run(["stop"]);
        check(`e2e: stop refuses a session that names ${JSON.stringify(name)}: nothing is killed or dropped`,
            stopped.status === 1 && alive(app.id) && calls() === "" && existsSync(file), `exit ${stopped.status}, alive ${alive(app.id)}, calls ${calls()} ${stopped.text}`);
        const script = sandbox.script("const { session } = checks; try { session(); console.log('went on'); } catch (e) { console.log(e.message); } checks.finish();");
        check(`e2e: checks.mjs refuses a session that names ${JSON.stringify(name)}`, script.text.includes("no end-to-end database"), script.text);
    }

    writeSession({ database: "fintrack_e2e_x", mongo: "mongodb://db.example.com:27017", processId: app.id, processStart: app.start });
    const far = run(["status"]);
    check("e2e: status refuses a session whose address is another machine", far.status === 1 && far.text.includes("not this machine") && calls() === "", far.text);
    const read = sandbox.script("try { checks.stored('budget_buckets'); console.log('went on'); } catch (e) { console.log(e.message); } checks.finish();");
    check("e2e: stored() refuses that session through status", read.text.includes("not this machine") && !read.text.includes("went on"), read.text);

    const other = app;
    writeSession({ database: "fintrack_e2e_x", processId: other.id, processStart: other.start - 100_000 });
    const reused = run(["stop"]);
    check("e2e: a process ID with another start time is not killed", reused.status === 0 && alive(other.id) && !existsSync(file), reused.text);
    check("e2e: its session's database is still dropped", calls().includes("getSiblingDB('fintrack_e2e_x'); target.dropDatabase()"), calls());
    kill(other.id);
    sandbox.forget();

    for (const address of ["mongodb://db.example.com:27017", "mongodb+srv://localhost", "mongodb://localhost:27017,10.1.2.3:27017", "mongodb://localhost.example.com", ["mongodb://me", "pw@10.1.2.3/?replicaSet=rs0"].join(":"), "mongodb://localhost/?proxyHost=10.1.2.3"]) {
        const started = run(["start"], { FINTRACK_TEST_MONGO: address });
        check(`e2e: start refuses ${address}`, started.status === 1 && calls() === "" && !existsSync(file) && !started.text.includes("pw@"), started.text);
    }

    for (const label of ["Bad", "a b", "x".repeat(21), "a';drop"]) {
        const started = run(["start", "-Label", label]);
        check(`e2e: start refuses the label ${label}`, started.status === 1 && calls() === "" && !existsSync(file), started.text);
    }

    writeFileSync(file, "");
    const blank = run(["stop"]);
    check("e2e: an empty session file is not taken for no session", blank.status === 1 && blank.text.includes("cannot be read") && existsSync(file) && calls() === "", blank.text);

    writeSession({ database: "fintrack_e2e_first" });
    const kept = readFileSync(file, "utf8");
    const second = run(["start"]);
    check("e2e: a second start is refused and leaves the session", second.status === 1 && second.text.includes("run stop first") && calls() === "" && readFileSync(file, "utf8") === kept, second.text);
    rmSync(file);

    writeFileSync(join(sandbox.stubs, "exists"), "");
    const taken = run(["start"]);
    check("e2e: start refuses a database that exists, and does not drop it", taken.status === 1 && taken.text.includes("exists already") && !calls().includes("dropDatabase") && !existsSync(file), taken.text);
    check("e2e: no session is left", session() === null, "");
}

// Start, status and stop around a stand-in app.
export function e2eSession(repo, check) {
    const sandbox = prepare(repo);
    const { run, file, session, calls, stubs } = sandbox;
    const app = () => JSON.parse(readFileSync(join(stubs, "app.json"), "utf8"));
    try {
        // Through pipes, as a caller reads it: a handle passed on to the app would keep them open until the time-out.
        const started = run(["start", "-Label", "t1"]);
        check("e2e: start returns while the app runs", started.status === 0 && alive(app().pid), `${started.status} ${started.text}`);
        const written = session();
        const { env } = app();
        check("e2e: the database name is generated from the label and the time", /^fintrack_e2e_t1_\d{14}$/.test(written?.database), written?.database);
        check("e2e: the app gets the database, the address and an owner", env.Mongo__DatabaseName === written.database
            && env.Mongo__ConnectionString === "mongodb://localhost:27017/?replicaSet=rs0" && env.FinTrack__LocalOwnerId === written.ownerId, JSON.stringify(env));
        check("e2e: the app gets the offline rates", env.FxRates__BaseAddress === "http://127.0.0.1:9/" && env.FxRates__Timeout === "00:00:02", JSON.stringify(env));
        check("e2e: the session records the process, its children and the log", written.processId > 0 && written.processStart > 0 && written.children.length > 0 && existsSync(written.log), JSON.stringify(written));
        const status = run(["status"]);
        check("e2e: status of a running session", status.status === 0 && status.text.includes(written.database), status.text);
        const stopped = run(["stop"]);
        check("e2e: stop ends the app, drops the database and removes the session", stopped.status === 0 && !alive(app().pid) && !existsSync(file)
            && calls().includes(`getSiblingDB('${written.database}'); target.dropDatabase()`) && readdirSync(stubs).every(name => !name.startsWith("db-")), stopped.text);
        check("e2e: stop can be run again", run(["stop"]).status === 0, "");
        check("e2e: status without a session fails", run(["status"]).status === 1, "");

        const live = run(["start", "-LiveRates"], { FxRates__BaseAddress: "http://127.0.0.1:9/" });
        check("e2e: -LiveRates passes no offline rates", live.status === 0 && app().env.FxRates__BaseAddress === undefined, `${live.text} ${JSON.stringify(app().env)}`);
        kill(app().pid);
        for (let tries = 0; tries < 50 && run(["status"]).status === 0; tries++) pause(100);
        const dead = run(["status"]);
        const cleared = run(["stop"]);
        check("e2e: stop cleans up after an app that has died", dead.status === 1 && cleared.status === 0 && !existsSync(file), `${dead.text} ${cleared.text}`);

        for (const [mode, message, what] of [["die", "stand-in failed", "an app that ends early"], ["elsewhere", "another database", "an app on another database"]]) {
            sandbox.forget();
            writeFileSync(join(stubs, "mode"), mode);
            const failed = run(["start"]);
            check(`e2e: start fails on ${what} and leaves nothing`, failed.status === 1 && failed.text.includes(message) && !existsSync(file)
                && calls().includes("dropDatabase") && !alive(app().pid), failed.text);
        }
    } finally {
        run(["stop"]);
    }
}

// The check helpers: what counts as a failure, and the Api through the session.
export function e2eChecks(repo, check) {
    const sandbox = prepare(repo);
    const script = sandbox.script;

    const failing = script(`
        checks.check("an undefined condition", undefined);
        checks.check("a truthy text", "yes");
        checks.check("a throwing condition", () => { throw new Error("boom"); });
        checks.equal("two undefined", undefined, undefined);
        checks.equal("a throwing value", () => nothing.here, 1);
        checks.equal("another value", { a: [1, "2"] }, { a: [1, 2] });
        checks.check("a true one", true);
        checks.finish();`);
    check("checks: undefined, a thrown error and a truthy value fail", failing.status === 1 && failing.text.includes("6 of 7 checks FAILED")
        && ["an undefined condition", "two undefined", "a throwing value", "another value"].every(name => failing.text.includes(`FAIL ${name}`)) && failing.text.includes("ok   a true one") && failing.text.includes("boom"), failing.text);

    const passing = script("checks.check('one', true); checks.equal('two', { a: '1.50' }, { a: '1.50' }); checks.finish();");
    check("checks: all passing exits 0", passing.status === 0 && passing.text.includes("2 checks, all passing"), passing.text);
    const empty = script("checks.finish();");
    check("checks: zero checks fail", empty.status === 1 && empty.text.includes("no checks"), empty.text);
    for (const [name, body] of [["a script that just ends", "checks.check('one', true);"], ["process.exit(0)", "checks.check('one', true); process.exit(0);"], ["an await that never ends", "checks.check('one', true); await new Promise(() => {});"]]) {
        const unfinished = script(body);
        check(`checks: ${name} without finish() fails`, unfinished.status !== 0 && unfinished.text.includes("without finish()"), `${unfinished.status} ${unfinished.text}`);
    }

    for (const [name, condition] of [["failing", false], ["passing", true]]) {
        const late = script(`setTimeout(() => checks.check("late one", ${condition}), 100); checks.check("one", true); checks.finish();`);
        check(`checks: a ${name} check after finish() fails the script`, late.status === 1 && late.text.includes("FAIL late one") && late.text.includes("after finish()"), `${late.status} ${late.text}`);
    }
    const swallowed = script("checks.check('one', false); checks.finish(); process.exit(0);");
    check("checks: process.exit(0) after a failed finish() does not pass", swallowed.status === 1, `${swallowed.status} ${swallowed.text}`);

    const values = script(`
        checks.check("a number is no amount", () => { try { checks.money(12.5, "PLN"); return false; } catch { return true; } });
        checks.equal("money", checks.money("12.50", "PLN"), { amount: "12.50", currency: "PLN" });
        checks.check("a version 7 ID", /^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(checks.newId()));
        checks.check("no session", () => { try { checks.session(); return false; } catch (e) { return e.message.startsWith("No end-to-end session"); } });
        checks.finish();`);
    check("checks: amounts are strings, IDs are version 7, no session throws", values.status === 0, values.text);

    sandbox.writeSession({ database: "fintrack_e2e_x" });
    const stale = script("await checks.api('GET', 'settings'); checks.finish();");
    check("checks: a session whose app does not run is not used", stale.status !== 0 && stale.text.includes("does not run"), stale.text);
    rmSync(sandbox.file);

    try {
        const started = sandbox.run(["start"]);
        const through = script(`
            const answer = await checks.api("GET", "/settings");
            checks.equal("status and code", [answer.status, answer.code, answer.json.title], [404, "settings.not_found", "none"]);
            checks.equal("all pages, amounts as text", (await checks.journal()).map(e => e.amount), ["1.10", "2.20"]);
            await checks.saveSettings();
            for (const path of ["http://example.com/x", "../../admin"]) {
                checks.check("outside the Api: " + path, await checks.api("GET", path).then(() => false, e => e.message.includes("relative")));
            }
            checks.finish();`);
        check("checks: the Api, the journal's pages and a seed through the session", started.status === 0 && through.status === 0 && through.text.includes("5 checks, all passing"), `${started.text} ${through.text}`);
        const forgotten = script("checks.check('one', true); checks.saveSettings(); checks.finish();");
        check("checks: a seed without await is never all passing", forgotten.status === 1 && forgotten.text.includes("saveSettings") && forgotten.text.includes("still ran")
            && !forgotten.text.includes("all passing"), `${forgotten.status} ${forgotten.text}`);
    } finally {
        sandbox.run(["stop"]);
    }
}

// A copy of the scripts in `repo` with two free ports and the stand-ins.
function prepare(repo) {
    const root = join(repo, "e2e");
    const scripts = join(root, ".claude/skills/e2e-run/scripts"), stubs = join(root, "stubs"), file = join(root, ".claude/state/e2e-session.json");
    for (const dir of [scripts, stubs, join(root, "scripts"), dirname(file)]) mkdirSync(dir, { recursive: true });
    const [apiPort, webPort] = freePorts();
    for (const [name, changes] of [
        ["e2e-session.ps1", [["$ApiPort = 7071", `$ApiPort = ${apiPort}`], ["$WebPort = 5180", `$WebPort = ${webPort}`]]],
        ["checks.mjs", [["http://localhost:7071/", `http://localhost:${apiPort}/`]]],
        ["browser.mjs", []],
    ]) {
        let text = readFileSync(join(source, name), "utf8");
        for (const [from, to] of changes) {
            if (text.split(from).length !== 2) throw new Error(`${name}: "${from}" is not there exactly once`);
            text = text.replace(from, () => to);
        }
        writeFileSync(join(scripts, name), text);
    }
    writeFileSync(join(root, "scripts/run-local.ps1"), "& node (Join-Path $PSScriptRoot 'app.mjs')\nexit $LASTEXITCODE\n");
    writeFileSync(join(root, "scripts/app.mjs"), standInApp(apiPort, webPort, stubs));
    // Logs each script it is given. A database exists when the file db-<name> does.
    writeFileSync(join(stubs, "mongosh.ps1"), [
        "$script = [string] $args[-1]",
        "Add-Content (Join-Path $PSScriptRoot 'calls.log') $script",
        "$marker = Join-Path $PSScriptRoot ('db-' + [regex]::Match($script, \"getSiblingDB\\('([^']*)'\\)\").Groups[1].Value)",
        "if ($script.Contains('dropDatabase')) { Remove-Item $marker -ErrorAction Ignore }",
        "[int] ((Test-Path $marker) -or (Test-Path (Join-Path $PSScriptRoot 'exists')))",
        "exit 0",
        "",
    ].join("\n"));

    const environment = extra => {
        const env = { ...process.env };
        const path = Object.keys(env).find(name => name.toUpperCase() === "PATH") ?? "PATH";
        env[path] = stubs + delimiter + env[path];
        for (const name of ["FINTRACK_TEST_MONGO", "FxRates__BaseAddress", "FxRates__Timeout"]) delete env[name];
        return { ...env, ...extra };
    };
    const log = join(stubs, "calls.log");
    return {
        file,
        stubs,
        run(args, env = {}) {
            const { status, stdout, stderr, error } = spawnSync("pwsh", ["-NoProfile", "-NonInteractive", "-File", join(scripts, "e2e-session.ps1"), ...args],
                { cwd: root, encoding: "utf8", env: environment(env), timeout: 60_000 });
            return { status, text: `${stdout}${stderr}${error?.message ?? ""}` };
        },
        // A check script outside the copy's scripts folder, as in a scratchpad.
        script(body) {
            const path = join(root, "check.mjs");
            writeFileSync(path, `import * as checks from ${JSON.stringify(pathToFileURL(join(scripts, "checks.mjs")).href)};\n${body}\n`);
            const { status, stdout, stderr } = spawnSync(process.execPath, [path], { cwd: root, encoding: "utf8", env: environment({}), timeout: 60_000 });
            return { status, text: stdout + stderr };
        },
        session: () => existsSync(file) ? JSON.parse(readFileSync(file, "utf8")) : null,
        writeSession: session => writeFileSync(file, JSON.stringify({ mongo: "mongodb://localhost:27017", processId: null, processStart: null, children: [], log: "", ...session })),
        calls: () => existsSync(log) ? readFileSync(log, "utf8") : "",
        forget: () => rmSync(log, { force: true }),
    };
}

// Answers as far as the scripts ask. It ends by itself, should a failed test leave it behind.
function standInApp(apiPort, webPort, stubs) {
    return `import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
const stubs = ${JSON.stringify(stubs)} + "/";
const mode = existsSync(stubs + "mode") ? readFileSync(stubs + "mode", "utf8") : "";
const env = Object.fromEntries(Object.entries(process.env).filter(([name]) => /^(Mongo|FinTrack|FxRates)__/.test(name)));
writeFileSync(stubs + "app.json", JSON.stringify({ pid: process.pid, env }));
if (mode === "die") { console.log("the stand-in failed"); process.exit(1); }
const answer = (response, status, body) => { response.writeHead(status, { "Content-Type": "application/json" }); response.end(body ? JSON.stringify(body) : ""); };
const handle = (request, response) => {
    const url = new URL(request.url, "http://localhost");
    if (url.pathname === "/api/v1/settings" && request.method === "GET") {
        if (mode !== "elsewhere") writeFileSync(stubs + "db-" + process.env.Mongo__DatabaseName, "");
        return answer(response, 404, { code: "settings.not_found", title: "none" });
    }
    if (url.pathname === "/api/v1/settings") return answer(response, 204);
    if (url.pathname === "/api/v1/journal") {
        const second = url.searchParams.get("cursor") === "next";
        return answer(response, 200, { entries: [{ amount: second ? "2.20" : "1.10" }], nextCursor: second ? null : "next" });
    }
    return answer(response, 200, {});
};
createServer(handle).listen(${webPort}, () => createServer(handle).listen(${apiPort}, () => console.log("FinTrack is running.")));
setTimeout(() => process.exit(0), 120000).unref();
`;
}

function freePorts() {
    const script = "const net = require('net'); const all = [0, 1].map(() => net.createServer().listen(0)); "
        + "Promise.all(all.map(s => new Promise(r => s.on('listening', r)))).then(() => { console.log(JSON.stringify(all.map(s => s.address().port))); all.forEach(s => s.close()); });";
    return JSON.parse(spawnSync(process.execPath, ["-e", script], { encoding: "utf8" }).stdout);
}

// A process that is nobody's child here, so that it is gone as soon as it is killed, and its start time.
function sleeper() {
    const script = "const c = require('child_process').spawn(process.execPath, ['-e', 'setTimeout(() => {}, 300000)'], { detached: true, stdio: 'ignore' }); c.unref(); console.log(c.pid);";
    const id = Number(spawnSync(process.execPath, ["-e", script], { encoding: "utf8" }).stdout);
    const start = Number(spawnSync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", `[DateTimeOffset]::new((Get-Process -Id ${id}).StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()`], { encoding: "utf8" }).stdout);
    return { id, start };
}

function alive(id) {
    try {
        process.kill(id, 0);
        return true;
    } catch {
        return false;
    }
}

function kill(id) {
    if (alive(id)) process.kill(id);
}

function pause(milliseconds) {
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, milliseconds);
}
