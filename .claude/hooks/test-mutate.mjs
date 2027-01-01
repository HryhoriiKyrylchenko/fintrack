// Self-test of scripts/dev/mutate.mjs: six sections of test-gate.mjs, which gives each a throwaway repository.
// A script stands in for dotnet. Like MSBuild, its build compiles a project again only when a source is newer than
// the output, and its tests read that output, so a write that keeps an old write time shows up here.

import { execFileSync, spawn, spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, utimesSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const scripts = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "scripts", "dev");

// Project A has 5 tests and project B 3. What a source says decides what "the tests" do with it.
const stub = `
import { spawn } from "node:child_process";
import { appendFileSync, existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from "node:fs";
const args = process.argv.slice(2), command = args[0];
const project = command === "build" ? args[1] : args[2];
appendFileSync(process.env.STUB_CALLS, command + " " + project + " " + args.slice(3).filter(a => !a.startsWith("-p:") && a !== "--no-build").join(" ") + "\\n");
const output = "obj/" + project.replaceAll("/", "_") + ".txt";
if (command === "build") {
    const source = readFileSync("src/a.cs", "utf8");
    if (source.includes("LINGER")) {
        // What a compiler is to dotnet: a process of the build that writes the output later. Outside Windows it stays
        // in the group of the call; on Windows it has to be detached to outlive this stub, as a compiler does.
        const outside = name => process.env.STUB_CALLS.replace("calls.txt", name);
        mkdirSync("obj", { recursive: true });
        const later = "const fs = require('node:fs'), [go, output, text] = process.argv.slice(1); let waited = 0; setInterval(() => { if (fs.existsSync(go)) { fs.writeFileSync(output, text); process.exit(0); } if (++waited > 1200) process.exit(0); }, 100);";
        const compiler = spawn(process.execPath, ["-e", later, outside("go.txt"), process.cwd() + "/" + output, source], { detached: process.platform === "win32", stdio: "ignore" });
        writeFileSync(outside("compiler.txt"), String(compiler.pid));
        writeFileSync(outside("hung.txt"), process.pid + "\\n");
        await new Promise(done => setTimeout(done, 60000));
    }
    const sources = readdirSync("src").sort().map(name => "src/" + name);
    const stale = !existsSync(output) || sources.some(file => statSync(file).mtimeMs > statSync(output).mtimeMs);
    const list = sources.join();
    const listed = output + ".list";
    if (stale || !existsSync(listed) || readFileSync(listed, "utf8") !== list) {
        const text = sources.map(file => readFileSync(file, "utf8")).join("");
        if (text.includes("NOCOMPILE")) { console.log(process.cwd() + "/src/a.cs(1,1): error CS1002: ; expected"); process.exit(1); }
        mkdirSync("obj", { recursive: true });
        writeFileSync(output, text);
        writeFileSync(listed, list);
    }
    process.exit(0);
}
const text = readFileSync(output, "utf8"), mine = project.endsWith("A") ? "A" : "B";
let total = mine === "A" ? 5 : 3, skipped = 0;
if (text.includes("KILLTOOL")) { process.kill(process.ppid, "SIGKILL"); process.exit(0); }
if (text.includes("HANG")) {
    writeFileSync(process.env.STUB_CALLS.replace("calls.txt", "hung.txt"), process.pid + "\\n");
    await new Promise(done => setTimeout(done, 60000));
}
if (text.includes("HOLD")) {
    // Ends when the test says so, or after half a minute.
    const release = process.env.STUB_CALLS.replace("calls.txt", "release.txt");
    for (let waited = 0; !existsSync(release) && waited < 300; waited++) await new Promise(done => setTimeout(done, 100));
}
if (text.includes("CRASH")) { console.log("Unhandled exception"); process.exit(134); }
if (text.includes("EXITONLY")) { console.log("  total: " + total + "\\n  failed: 0"); process.exit(3); }
if (text.includes("FEWER")) total -= 1;
if (text.includes("ZERO_" + mine)) total = 0;
if (text.includes("SKIPALL")) skipped = total;
let failed = 0;
if (text.includes("BREAK_" + mine)) {
    failed = 2;
    console.log("failed " + mine + ".First(value: 1) (12ms)\\n  Shouldly.ShouldAssertException\\nfailed " + mine + ".Second (1s 003ms)");
}
console.log("Test run summary: done\\n  total: " + total + "\\n  failed: " + failed + "\\n  succeeded: " + (total - failed - skipped) + "\\n  skipped: " + skipped);
process.exit(failed ? 2 : 0);
`;

function sandbox(repo) {
    const outside = mkdtempSync(join(tmpdir(), "fintrack-mutatetest-"));
    copyFileSync(join(scripts, "mutate.mjs"), join(repo, "scripts/dev/mutate.mjs"));
    write(repo, ".gitignore", ".claude/state/\n.claude/metrics/\nlocal.settings.json\nbin/\n");
    write(repo, "src/a.cs", "class A { one; two; }\n");
    write(repo, "src/b.cs", "class B;\n");
    write(repo, "tests/A/A.csproj", "<Project />\n");
    write(repo, "tests/B/B.csproj", "<Project />\n");
    write(repo, "local.settings.json", "{}\n");
    execFileSync("git", ["add", "-A"], { cwd: repo });
    write(outside, "dotnet.mjs", stub);
    const temp = join(outside, "temp");
    mkdirSync(temp);
    const env = { ...process.env, TEMP: temp, TMP: temp, TMPDIR: temp, FINTRACK_DOTNET_SCRIPT: join(outside, "dotnet.mjs"), STUB_CALLS: join(outside, "calls.txt") };
    let lists = 0;
    // A path in `outside` is a list that is there already.
    const run = (list, args = []) => {
        const given = typeof list === "string" && list.startsWith(outside), path = given ? list : join(outside, `list-${++lists}.json`);
        if (list !== null && !given) writeFileSync(path, typeof list === "string" ? list : JSON.stringify(list));
        rmSync(env.STUB_CALLS, { force: true });
        const result = spawnSync(process.execPath, [join(repo, "scripts/dev/mutate.mjs"), ...(list === null ? [] : [path]), ...args], { cwd: repo, encoding: "utf8", env, timeout: 90000 });
        const file = path.replace(".json", ".result.json");
        return {
            status: result.status, output: `${result.stdout}${result.stderr}`, path,
            report: existsSync(file) ? JSON.parse(readFileSync(file, "utf8")) : null,
            calls: existsSync(env.STUB_CALLS) ? readFileSync(env.STUB_CALLS, "utf8").trim().split("\n").map(line => line.trim()) : [],
        };
    };
    // The one copy and the lock beside it.
    const home = join(temp, "fintrack-mutate");
    const folder = () => existsSync(home) ? readdirSync(home).find(name => !name.includes(".")) : undefined;
    const copy = (path = "") => join(home, folder() ?? "none", "tree", path);
    // A run with a mutation that hangs, left going on. Returns when its test run has begun; stop() kills the tool
    // and then the stub, which outlives it.
    const start = list => {
        const path = join(outside, `list-${++lists}.json`), hung = join(outside, "hung.txt");
        writeFileSync(path, JSON.stringify(list));
        rmSync(hung, { force: true });
        const tool = spawn(process.execPath, [join(repo, "scripts/dev/mutate.mjs"), path], { cwd: repo, env, stdio: "ignore" });
        for (let waited = 0; !existsSync(hung) || !readFileSync(hung, "utf8").endsWith("\n"); waited++) {
            if (waited > 600) { tool.kill("SIGKILL"); throw new Error("the run that should hang did not begin"); }
            pause(100);
        }
        const stub = Number(readFileSync(hung, "utf8"));
        return {
            pid: tool.pid,
            stub,
            kill: () => { tool.kill("SIGKILL"); pause(500); },
            stop: () => {
                tool.kill("SIGKILL");
                try { process.kill(stub, "SIGKILL"); } catch { /* it has ended */ }
                pause(500);
            },
        };
    };
    return { outside, env, run, start, home, folder, copy, remove: () => rmSync(outside, { recursive: true, force: true, maxRetries: 5 }) };
}

// A mutation of src/a.cs that replaces "one" with the given word.
const mutation = (name, word, tests = ["tests/A"], more = {}) => ({ name, file: "src/a.cs", old: "one", new: word, tests, ...more });

export function mutateOutcomes(repo, check) {
    const box = sandbox(repo);
    try {
        const before = snapshot(repo);
        const filtered = { project: "tests/A", filter: ["--filter-class", "*Goal*"] };
        const list = [
            mutation("caught", "BREAK_A"),
            mutation("survived", "uno"),
            mutation("not compiled", "NOCOMPILE"),
            mutation("crashed", "CRASH"),
            mutation("exit alone", "EXITONLY"),
            mutation("fewer tests", "FEWER"),
            mutation("by the second project", "BREAK_B", ["tests/A", "tests/B"]),
            mutation("by the first project", "BREAK_A", [filtered, "tests/B"]),
            { name: "two edits", edits: [{ file: "src/a.cs", old: "two", new: "BREAK" }, { file: "src/a.cs", old: "BREAK", new: "BREAK_A" }, { file: "src/b.cs", old: "B", new: "C" }], tests: ["tests/A"] },
            mutation("survived after the others", "eins"),
        ];
        const { status, output, report, calls } = box.run(list);
        const of = name => report?.mutations.find(m => m.name === name) ?? { runs: [] };
        const expect = (name, ok) => check(`mutate.mjs: ${name}`, ok, `exit ${status}. ${JSON.stringify(of(name))} ${output.slice(-2500)}`);

        for (const [name, outcome] of [["caught", "caught"], ["survived", "survived"], ["not compiled", "not compiled"], ["crashed", "no result"], ["exit alone", "no result"], ["fewer tests", "no result"], ["by the second project", "caught"], ["by the first project", "caught"], ["two edits", "caught"], ["survived after the others", "survived"]]) {
            expect(name, of(name).outcome === outcome);
        }
        expect("caught names the project, the count and the tests", output.includes("[1/10] caught: caught: 2 failed in tests/A: A.First, A.Second (") && of("caught").runs[0].names.join() === "A.First(value: 1),A.Second");
        expect("not compiled shows the error without the copy's path", output.includes("not compiled: src/a.cs(1,1): error CS1002") || output.includes("not compiled: src\\a.cs(1,1): error CS1002"));
        expect("the log is named only for what was not caught", of("survived").log && output.includes(of("survived").log) && !output.includes(of("caught").log) && readFileSync(of("survived").log, "utf8").includes("total: 5"));
        expect("the tests run in order until one catches it", of("by the first project").runs.length === 1 && of("by the second project").runs.length === 2);
        expect("the filter reaches the run", calls.includes("test tests/A --filter-class *Goal*"));
        expect("one baseline for each project and filter", report?.baseline.length === 3 && calls.slice(0, 6).filter(call => call.startsWith("test ")).length === 3);
        expect("the summary", report?.summary === "10 mutations, each applied alone: 4 caught, 2 survived, 1 not compiled, 3 no result" && output.includes(report.summary) && report.status === "complete");
        expect("a mutation that was not caught gives exit 1", status === 1);
        expect("the copy is restored", readFileSync(box.copy("src/a.cs"), "utf8") === "class A { one; two; }\n" && readFileSync(box.copy("src/b.cs"), "utf8") === "class B;\n");
        expect("the repository is byte for byte unchanged", snapshot(repo) === before);
        expect("the lock is gone", !readdirSync(box.home).some(name => name.endsWith(".lock")));

        const caught = box.run([mutation("caught", "BREAK_A")]);
        check("mutate.mjs: all caught gives exit 0", caught.status === 0 && caught.report?.summary === "1 mutation, each applied alone: 1 caught", `exit ${caught.status}. ${caught.output}`);
        const hung = box.run([mutation("hangs", "HANG"), mutation("next", "BREAK_A")], ["--timeout", "0.1"]);
        check("mutate.mjs: a run that does not end is timed out, and the next one runs", hung.status === 1 && hung.report?.mutations.map(m => m.outcome).join() === "timed out,caught", `exit ${hung.status}. ${hung.output}`);
    } finally {
        box.remove();
    }
}

export function mutateRefusals(repo, check) {
    const box = sandbox(repo);
    try {
        const refused = (name, list, shown, args) => {
            const { status, output, calls, report } = box.run(list, args);
            check(`mutate.mjs: ${name}`, status === 2 && calls.length === 0 && report === null && shown.every(text => output.includes(text)), `exit ${status}, calls ${calls.length}. ${output}`);
        };
        refused("every problem of the list at once, before anything is built", [
            mutation("twice", "x"), mutation("twice", "y"),
            { name: "no match", file: "src/a.cs", old: "three", new: "x", tests: ["tests/A"] },
            { name: "two matches", file: "src/a.cs", old: ";", new: "x", tests: ["tests/A"] },
            { name: "same", file: "src/a.cs", old: "one", new: "one", tests: ["tests/A"] },
            { name: "outside", file: "../x.cs", old: "one", new: "x", tests: ["tests/A"] },
            { name: "a script", file: "scripts/dev/mutate.mjs", old: "Project", new: "x", tests: ["tests/A"] },
            { name: "ignored", file: "src/bin/x.cs", old: "one", new: "x", tests: ["tests/A"] },
            mutation("no project", "x", ["tests/C"]),
            mutation("no tests", "x", []),
            mutation("bad filter", "x", [{ project: "tests/A", filter: "*Goal*" }]),
            { file: "src/a.cs", old: "one", new: "x", tests: ["tests/A"] },
        ], ["11 problems", "twice: the name is used twice", "no match: \"old\" matches 0 times", "two matches: \"old\" matches 2 times", "same: \"new\" is the same", "outside: ../x.cs is not a file under src/",
            "a script: scripts/dev/mutate.mjs is not a file under src/ or tests/", "ignored: src/bin/x.cs is not a file that git lists", "no project: there is no test project tests/C", "no tests: it names no tests", "bad filter: \"filter\" is a list", "mutation 12: it has no name"]);
        refused("a list that is no JSON", "[", ["cannot be read"]);
        refused("an empty list", [], ["at least one mutation"]);
        refused("no list", null, ["name the list"]);
        refused("an unknown argument", [mutation("m", "x")], ["unknown argument"], ["--fast"]);
        refused("a time-out that is no number", [mutation("m", "x")], ["number of minutes"], ["--timeout", "soon"]);
        const inside = spawnSync(process.execPath, [join(repo, "scripts/dev/mutate.mjs"), join(repo, "list.json")], { cwd: repo, encoding: "utf8" });
        check("mutate.mjs: a list inside the repository", inside.status === 2 && inside.stderr.includes("outside the repository"), `exit ${inside.status}. ${inside.stderr}`);

        const baseline = (name, source, shown, tests = ["tests/A"]) => {
            write(repo, "src/b.cs", source);
            const { status, output, calls, report } = box.run([mutation("m", "BREAK_A", tests)]);
            check(`mutate.mjs: ${name}`, status === 2 && calls.length > 0 && report?.status === "could not run" && report.mutations.length === 0 && ["nothing was mutated", ...shown].every(text => output.includes(text)), `exit ${status}. ${output}`);
        };
        baseline("a test that fails without a mutation", "BREAK_A\n", ["tests/A: 2 tests fail"]);
        baseline("a baseline that runs no test", "ZERO_A\n", ["no test ran"]);
        baseline("a baseline that only skips", "SKIPALL\n", ["no test ran"]);
        baseline("a baseline that does not build", "NOCOMPILE\n", ["not compiled"]);
        baseline("one failing baseline of two", "BREAK_B\n", ["tests/B: 2 tests fail"], ["tests/A", "tests/B"]);
        write(repo, "src/b.cs", "class B;\n");

        const old = join(box.outside, "old.json"), oldResult = join(box.outside, "old.result.json");
        writeFileSync(old, "[]");
        writeFileSync(oldResult, "{}");
        const stale = box.run(old);
        check("mutate.mjs: a refused list leaves no result of an earlier run", stale.status === 2 && !existsSync(oldResult), `exit ${stale.status}. ${stale.output}`);

        const inTests = box.run([{ name: "m", file: "tests/A/A.csproj", old: readFileSync(join(repo, "tests/A/A.csproj"), "utf8"), new: "changed", tests: ["tests/A"] }]);
        check("mutate.mjs: a file under tests/ can be mutated", inTests.status === 1 && inTests.report?.mutations[0].outcome === "survived", `exit ${inTests.status}. ${inTests.output}`);

        const good = box.run([mutation("m", "BREAK_A")]);
        check("mutate.mjs: after the refusals the copy works", good.status === 0, `exit ${good.status}. ${good.output}`);
        const lock = join(box.home, `${box.folder()}.lock`);
        const other = box.start([mutation("m", "HANG")]);
        try {
            refused("a second run while one is going on", [mutation("m", "BREAK_A")], [`another run (process ${other.pid})`]);
            refused("--clean while one is going on", null, ["another run"], ["--clean"]);
            check("mutate.mjs: the other run keeps its lock and copy", existsSync(lock) && existsSync(box.copy("src/a.cs")), "something was removed");
        } finally {
            other.stop();
        }
    } finally {
        box.remove();
    }
}

export function mutateCopy(repo, check) {
    const box = sandbox(repo);
    try {
        const run = (list = [mutation("m", "BREAK_A")], args) => box.run(list, args);
        const content = path => existsSync(box.copy(path)) ? readFileSync(box.copy(path), "utf8") : null;
        const expect = (name, ok, result) => check(`mutate.mjs: ${name}`, ok, `exit ${result.status}. ${result.output}`);

        write(repo, "src/new.cs", "class New;\n");
        write(repo, "docs/gone.md", "Soon gone\n");
        execFileSync("git", ["add", "docs/gone.md"], { cwd: repo });
        let result = run();
        expect("untracked and uncommitted files are copied", result.status === 0 && content("src/new.cs") === "class New;\n" && content("docs/gone.md") !== null, result);
        expect("an ignored file is not copied", content("local.settings.json") === null, result);
        expect("git's own folder is not copied", !existsSync(box.copy(".git")), result);

        // Deleted in the working tree but still tracked, and deleted without git ever knowing it.
        rmSync(join(repo, "docs/gone.md"));
        rmSync(join(repo, "src/new.cs"));
        writeFileSync(box.copy("src/built.dll"), "built");
        result = run();
        expect("a file that is gone from the repository is removed", result.status === 0 && content("docs/gone.md") === null && content("src/new.cs") === null, result);
        expect("what the tool did not copy stays", content("src/built.dll") === "built", result);

        // A changed file with an old write time, as after a copy that keeps times: it must still be compiled.
        write(repo, "src/b.cs", "class B { BREAK_A }\n");
        utimesSync(join(repo, "src/b.cs"), new Date(2000, 0), new Date(2000, 0));
        result = run([mutation("m", "uno")]);
        expect("a changed file is compiled again, whatever its write time", result.status === 2 && result.output.includes("2 tests fail"), result);
        write(repo, "src/b.cs", "class B;\n");

        // The stub kills the tool while the mutation is in the copy.
        result = run([mutation("m", "KILLTOOL")]);
        expect("a killed run leaves the copy mutated and the repository as it was", result.status !== 0 && content("src/a.cs").includes("KILLTOOL") && readFileSync(join(repo, "src/a.cs"), "utf8").includes("one"), result);
        const stamp = statSync(box.copy("src/a.cs")).mtimeMs;
        result = run([mutation("m", "uno")]);
        expect("the next run takes over the lock and repairs the copy", result.status === 1 && result.report?.mutations[0].outcome === "survived" && content("src/a.cs") === "class A { one; two; }\n" && statSync(box.copy("src/a.cs")).mtimeMs > stamp, result);

        writeFileSync(box.copy("src/built.dll"), "built");
        result = run([mutation("m", "BREAK_A")], ["--clean"]);
        expect("--clean starts from an empty copy", result.status === 0 && content("src/built.dll") === null && content("src/a.cs") !== null, result);
        result = run(null, ["--clean"]);
        expect("--clean alone removes the folder", result.status === 0 && box.folder() === undefined, result);
    } finally {
        box.remove();
    }
}

// Several runs that start at once after a killed one: one gets the copy, and only it looks after what was left.
// The run that wins is held in its test until all the others have ended, so that every one of them meets its lock.
const together = `
import { spawn } from "node:child_process";
import { writeFileSync } from "node:fs";
const [tool, release, ...lists] = process.argv.slice(2);
let ended = 0;
console.log(JSON.stringify(await Promise.all(lists.map(list => new Promise(done => {
    const child = spawn(process.execPath, [tool, list]);
    let output = "";
    child.stdout.on("data", data => { output += data; });
    child.stderr.on("data", data => { output += data; });
    child.on("close", status => {
        if (++ended === lists.length - 1) writeFileSync(release, "");
        done({ status, output });
    });
})))));
`;

function startsAtOnce(box, repo, check) {
    write(box.outside, "together.mjs", together);
    const lists = Array.from({ length: 5 }, (_, i) => join(box.outside, `together-${i}.json`));
    for (const list of lists) writeFileSync(list, JSON.stringify([mutation("m", "HOLD")]));
    const release = join(box.outside, "release.txt");
    for (let round = 1; round <= 2; round++) {
        // What a killed run leaves behind.
        writeFileSync(join(box.home, `${box.folder()}.lock`), "999999");
        rmSync(release, { force: true });
        const { stdout, stderr } = spawnSync(process.execPath, [join(box.outside, "together.mjs"), join(repo, "scripts/dev/mutate.mjs"), release, ...lists], { cwd: repo, encoding: "utf8", env: box.env, timeout: 90000 });
        const runs = stdout ? JSON.parse(stdout) : [];
        const winners = runs.filter(run => run.output.includes("1 survived"));
        const refused = runs.filter(run => run.status === 2 && run.output.includes("another run"));
        check(`mutate.mjs: of several starts on a killed run's lock exactly one runs (round ${round})`, winners.length === 1 && winners[0].status === 1 && refused.length === lists.length - 1,
            `${winners.length} ran, ${refused.length} refused. ${stderr} ${runs.map(run => `[${run.status}] ${run.output.slice(-400)}`).join(" ")}`);
    }
}

// A run that is killed while its test goes on: the lock must not stay with the processes it started.
function killedWhileTesting(box, check) {
    const running = box.start([mutation("m", "HANG")]);
    try {
        running.kill();
        const result = box.run([mutation("m", "BREAK_A")]);
        check("mutate.mjs: a killed run whose test still runs does not keep the lock", result.status === 0, `exit ${result.status}. ${result.output}`);
    } finally {
        running.stop();
    }
}

// A copy that one run has built, for the sections about what a killed run leaves behind.
function built(repo, section) {
    const box = sandbox(repo);
    const started = [];
    try {
        box.run([mutation("m", "BREAK_A")]);
        section(box, started);
    } finally {
        for (const pid of started) if (alive(pid)) process.kill(pid, "SIGKILL");
        // Windows frees a program's file a moment after its process has ended.
        box.remove();
    }
}

export function mutateStarts(repo, check) {
    built(repo, box => startsAtOnce(box, repo, check));
}

export function mutateRecordedCall(repo, check) {
    built(repo, (box, started) => recordedCall(box, repo, check, started));
}

// A killed run can leave a test process running from the copy. A copy of node stands for such a test program.
export function mutateLeftovers(repo, check) {
    built(repo, (box, started) => {
        const program = process.platform === "win32" ? "test.exe" : "test";
        const inside = box.copy(`tests/A/bin/${program}`), beside = join(box.outside, "bin", program);
        const [leftover, outsider] = [inside, beside].map(path => {
            mkdirSync(dirname(path), { recursive: true });
            copyFileSync(process.execPath, path);
            const pid = orphan(path);
            started.push(pid);
            return pid;
        });
        // What a killed run leaves behind.
        writeFileSync(join(box.home, `${box.folder()}.lock`), "999999");
        const running = started.every(alive);
        const result = box.run([mutation("m", "BREAK_A")], ["--clean"]);
        const output = `exit ${result.status}, running before: ${running}. ${result.output}`;
        check("mutate.mjs: a leftover process of the copy is stopped and named", running && result.status === 0 && ended(started, leftover) && result.output.includes(`stopping process ${leftover},`), output);
        check("mutate.mjs: a process outside the copy keeps running", alive(outsider) && !result.output.includes(`process ${outsider},`), output);
        killedWhileTesting(box, check);
    });
}

// Runs the tool, and lets the stub's compiler write once the tool says that it waits for it.
const released = `
import { spawn } from "node:child_process";
import { writeFileSync } from "node:fs";
const [tool, list, go] = process.argv.slice(2);
const child = spawn(process.execPath, [tool, list]);
let output = "", given = false;
const take = data => {
    output += data;
    if (!given && output.includes("waiting for")) { given = true; writeFileSync(go, ""); }
};
child.stdout.on("data", take);
child.stderr.on("data", take);
child.on("close", status => console.log(JSON.stringify({ status, output })));
`;

// The dotnet call of a killed run: recorded, and stopped or waited for by the next run.
function recordedCall(box, repo, check, started) {
    const windows = process.platform === "win32";
    const file = join(box.home, `${box.folder()}.call.json`), lock = join(box.home, `${box.folder()}.lock`);
    const go = join(box.outside, "go.txt"), compilerFile = join(box.outside, "compiler.txt");
    const output = () => readFileSync(box.copy("obj/tests_A.txt"), "utf8");
    const survivor = () => box.run([mutation("m", "uno")]);
    const good = result => result.status === 1 && result.report?.mutations[0].outcome === "survived" && !output().includes("LINGER");
    check("mutate.mjs: a run that ends leaves no record of a dotnet call", !existsSync(file), file);

    // A run killed while its build goes on. `rootToo` ends the stub as well, so that only its compiler is left. On
    // Windows the stub ends with the tool in any case.
    const killedBuild = rootToo => {
        rmSync(go, { force: true });
        const running = box.start([mutation("m", "LINGER BREAK_A")]);
        const compiler = Number(readFileSync(compilerFile, "utf8"));
        started.push(running.stub, compiler);
        const call = existsSync(file) ? JSON.parse(readFileSync(file, "utf8")) : {};
        const found = windows
            ? Number(execFileSync("powershell", ["-NoProfile", "-NonInteractive", "-Command", `[DateTimeOffset]::new((Get-CimInstance Win32_Process -Filter 'ProcessId=${running.stub}').CreationDate.ToUniversalTime()).ToUnixTimeMilliseconds()`], { encoding: "utf8" }))
            : startTicks(running.stub);
        check("mutate.mjs: the record names the running dotnet call and its start", call.pid === running.stub && (windows ? found >= call.from - 100 && found <= call.to + 100 : found === call.start), `${JSON.stringify(call)}, process ${running.stub} started ${found}`);
        if (rootToo) running.stop();
        else running.kill();
        ended(started, running.stub);
        return { stub: running.stub, compiler };
    };

    let left = killedBuild(true);
    write(box.outside, "released.mjs", released);
    const list = join(box.outside, "released.json");
    writeFileSync(list, JSON.stringify([mutation("m", "uno")]));
    const alone = alive(left.compiler);
    const { stdout } = spawnSync(process.execPath, [join(box.outside, "released.mjs"), join(repo, "scripts/dev/mutate.mjs"), list, go], { cwd: repo, encoding: "utf8", env: box.env, timeout: 90000 });
    const waited = JSON.parse(stdout || "{}");
    const at = waited.output?.indexOf(`waiting for processes of a killed run's dotnet build to end: `) ?? -1;
    const over = ended(started, left.compiler);
    check("mutate.mjs: what a killed build started is waited for before the copy is brought in line", alone && over && at >= 0 && at < waited.output.indexOf("copy: ") && waited.output.includes(String(left.compiler)), `running before: ${alone}. ${waited.status} ${waited.output}`);
    let after = JSON.parse(existsSync(list.replace(".json", ".result.json")) ? readFileSync(list.replace(".json", ".result.json"), "utf8") : "null");
    check("mutate.mjs: the copy is right after the waiting", good({ status: waited.status, report: after }), `${waited.status} ${waited.output}`);

    if (!windows) {
        left = killedBuild(false);
        const running = alive(left.stub) && alive(left.compiler);
        const result = survivor();
        const over = [left.stub, left.compiler].map(pid => ended(started, pid)).every(Boolean);
        check("mutate.mjs: a build that goes on after a killed run is stopped with its processes", running && over && result.output.includes(`stopping process ${left.stub}, left over from a killed run: dotnet build`) && good(result), `running before: ${running}. ${result.status} ${result.output}`);
    }

    // A live process stands for the recorded call. Its record is written here, as Windows ends the real one.
    const program = () => {
        const code = "const before = Date.now(); const child = require('node:child_process').spawn(process.execPath, ['-e', 'setTimeout(() => {}, 60000)'], { detached: true, stdio: 'ignore' }); console.log(JSON.stringify([child.pid, before, Date.now(), process.pid])); child.unref();";
        const [pid, from, to, parent] = JSON.parse(execFileSync(process.execPath, ["-e", code], { encoding: "utf8" }));
        started.push(pid);
        const start = windows ? { from, to } : { start: startTicks(pid), boot: readFileSync("/proc/sys/kernel/random/boot_id", "utf8").trim() };
        return { pid, parent, call: { pid, command: "build", ...start } };
    };
    const leftBehind = text => {
        writeFileSync(lock, "999999");
        writeFileSync(file, text);
        return survivor();
    };

    const stranger = program();
    const other = windows ? { ...stranger.call, from: stranger.call.from - 3600000, to: stranger.call.to - 3600000 } : { ...stranger.call, start: `${Number(stranger.call.start) - 1}` };
    let result = leftBehind(JSON.stringify(other));
    check("mutate.mjs: a process that has the recorded ID but another start is left alone", alive(stranger.pid) && !result.output.includes(`process ${stranger.pid},`) && good(result) && !existsSync(file), `${result.status} ${result.output}`);

    for (const [name, text] of [["half written", JSON.stringify(stranger.call).slice(0, 20)], ["without a start", JSON.stringify({ pid: stranger.pid })]]) {
        result = leftBehind(text);
        check(`mutate.mjs: a record that is ${name} stops neither a run nor a process`, alive(stranger.pid) && good(result) && !existsSync(file), `${result.status} ${result.output}`);
    }

    // After a restart the recorded ID means nothing. On Windows a stranger can have it as the ID of its parent.
    const [name, old] = windows
        ? ["a child of the recorded ID is neither waited for nor stopped", { pid: stranger.parent, command: "build", from: 1000, to: 2000 }]
        : ["a process with the recorded ID and start is left alone", { ...stranger.call, boot: "another" }];
    result = leftBehind(JSON.stringify(old));
    check(`mutate.mjs: with a record from before the boot ${name}`, alive(stranger.pid) && !result.output.includes("killed run's dotnet") && !result.output.includes(`process ${stranger.pid},`) && good(result) && !existsSync(file), `${result.status} ${result.output}`);

    result = leftBehind(JSON.stringify(stranger.call));
    const stopped = ended(started, stranger.pid);
    check("mutate.mjs: the recorded process is stopped and named", stopped && result.output.includes(`stopping process ${stranger.pid}, left over from a killed run: dotnet build`) && good(result) && !existsSync(file), `${result.status} ${result.output}`);
}

// Whether a process has ended. One that has is taken off the list of those to kill at the end: its ID may be given
// to another.
function ended(started, pid) {
    if (alive(pid)) return false;
    const at = started.indexOf(pid);
    if (at >= 0) started.splice(at, 1);
    return true;
}

// Field 22 of /proc/<pid>/stat.
function startTicks(pid) {
    const text = readFileSync(`/proc/${pid}/stat`, "utf8");
    return text.slice(text.lastIndexOf(")") + 2).split(" ")[19];
}

// Started by a process that ends at once, as after a hard kill: nothing here has to wait for it.
function orphan(program) {
    const code = "const child = require('node:child_process').spawn(process.argv[1], ['-e', 'setTimeout(() => {}, 60000)'], { detached: true, stdio: 'ignore' }); console.log(child.pid); child.unref();";
    return Number(execFileSync(process.execPath, ["-e", code, program], { encoding: "utf8" }));
}

function alive(pid) {
    try {
        process.kill(pid, 0);
        return true;
    } catch {
        return false;
    }
}

// Every file of the repository with its content, git's own folder left out.
function snapshot(repo) {
    return readdirSync(repo, { recursive: true, withFileTypes: true })
        .filter(entry => entry.isFile())
        .map(entry => join(entry.parentPath, entry.name))
        .filter(path => !/[\\/]\.git[\\/]/.test(path))
        .sort()
        .map(path => `${path}\n${readFileSync(path, "base64")}`)
        .join("\n");
}

function pause(milliseconds) {
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, milliseconds);
}

function write(repo, path, content) {
    mkdirSync(dirname(join(repo, path)), { recursive: true });
    writeFileSync(join(repo, path), content);
}
