// Self-test of scripts/dev/weekly-issue.mjs: a section of test-gate.mjs. A server on this machine stands in for
// GitHub; nothing leaves the machine. The script runs beside it, not with spawnSync, which would stop the server.

import { spawn } from "node:child_process";
import { copyFileSync, readFileSync } from "node:fs";
import { createServer } from "node:http";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const token = "invented-token-0000";
const title = "Scheduled checks are failing";

export async function weeklyIssue(repo, check) {
    copyFileSync(join(root, "scripts/dev/weekly-issue.mjs"), join(repo, "scripts/dev/weekly-issue.mjs"));
    const job = (id, name, conclusion, status = "completed") => ({ id, name, status, conclusion });
    const own = job(99, "Report failed checks", null, "in_progress");
    const green = [job(1, "Vulnerable packages", "success"), job(2, "Skipped", "skipped"), job(3, "Neutral", "neutral"), own];

    // What the server holds; "broken" maps a method to the status it answers with.
    let jobs, issues, writes, asked, broken, pageSize = 100;
    const server = createServer((request, response) => {
        let text = "";
        request.on("data", data => { text += data; });
        request.on("end", () => {
            const url = new URL(request.url, "http://localhost");
            const send = (status, value) => {
                response.writeHead(status, { "content-type": "application/json" });
                response.end(JSON.stringify(value));
            };
            asked.push(`${request.method} ${url.pathname}${url.search}`);
            if (request.headers.authorization !== `Bearer ${token}`) return send(401, {});
            if (broken[request.method]) return send(broken[request.method], { message: `echo ${request.headers.authorization}` });
            const page = Number(url.searchParams.get("page"));
            if (url.pathname === "/repos/o/r/actions/runs/7/jobs") return send(200, { total_count: jobs.length, jobs: jobs.slice((page - 1) * pageSize, page * pageSize) });
            if (request.method === "GET" && url.pathname === "/repos/o/r/issues") return send(200, issues.slice((page - 1) * 100, page * 100));
            if (request.method !== "POST") return send(404, {});
            const body = JSON.parse(text);
            writes.push({ path: url.pathname, ...body });
            if (url.pathname === "/repos/o/r/issues") {
                issues.push({ number: 41, user: { login: "github-actions[bot]" }, ...body });
                return send(201, { number: 41 });
            }
            send(201, { id: 1 });
        });
    });
    await new Promise(done => server.listen(0, "127.0.0.1", done));

    const env = { ...process.env, GITHUB_API_URL: `http://127.0.0.1:${server.address().port}`, GITHUB_SERVER_URL: "https://github.test", GITHUB_REPOSITORY: "o/r", GITHUB_RUN_ID: "7", GITHUB_TOKEN: token };
    const run = async (state = {}, extra = {}) => {
        ({ jobs = green, issues = [], broken = {}, pageSize = 100 } = state);
        writes = [];
        asked = [];
        const child = spawn(process.execPath, [join(repo, "scripts/dev/weekly-issue.mjs")], { cwd: repo, env: { ...env, ...extra }, timeout: 20000 });
        let output = "";
        child.stdout.on("data", data => { output += data; });
        child.stderr.on("data", data => { output += data; });
        const status = await new Promise(done => child.on("close", done));
        return { status, output };
    };
    const expect = (name, result, passed) => check(`weekly-issue: ${name}`, passed && !result.output.includes(token), `exit ${result.status}. ${result.output} asked ${asked.join(", ")}; wrote ${JSON.stringify(writes)}`);

    try {
        let result = await run();
        expect("no job failed: nothing changes", result, result.status === 0 && result.output === "weekly-issue: no job failed; nothing changed.\n" && writes.length === 0 && asked.length === 1);

        const failing = [...green, job(4, "Mutation testing (Shared.Kernel)", "failure")];
        result = await run({ jobs: failing });
        const [created] = writes;
        const line = "- `Mutation testing (Shared.Kernel)`: failure ([log](https://github.test/o/r/actions/runs/7/job/4))";
        expect("a first failure opens an issue", result, result.status === 0 && writes.length === 1 && created.path === "/repos/o/r/issues" && created.title === title
            && created.body.startsWith("<!-- fintrack:weekly-checks -->\n") && created.body.includes("close it when the cause is fixed")
            && created.body.includes(`Failed in [this run](https://github.test/o/r/actions/runs/7):\n\n${line}\n`)
            && !created.body.includes("Vulnerable") && !created.body.includes("Report failed checks") && !/@|labels/.test(JSON.stringify(created))
            && asked[0] === "GET /repos/o/r/actions/runs/7/jobs?filter=latest&per_page=100&page=1" && asked[1].includes("creator=github-actions%5Bbot%5D"));
        const ours = { number: 41, user: { login: "github-actions[bot]" }, title, body: created?.body };

        result = await run({ jobs: failing, issues: [ours] });
        expect("a second failure comments on it", result, result.status === 0 && writes.length === 1 && writes[0].path === "/repos/o/r/issues/41/comments" && writes[0].body.includes(line));

        result = await run({ jobs: [...green, job(5, "End-to-end tests", "cancelled"), job(6, "Slow", "timed_out")], issues: [ours] });
        expect("a job that ran out of time counts", result, result.status === 0 && writes[0]?.body.includes("`End-to-end tests`: cancelled") && writes[0].body.includes("`Slow`: timed_out"));

        const others = [
            { number: 1, user: { login: "someone" }, title, body: ours.body },
            { number: 2, user: { login: "github-actions[bot]" }, title, body: ours.body, pull_request: {} },
            { number: 3, user: { login: "github-actions[bot]" }, title, body: null },
            { number: 4, user: { login: "github-actions[bot]" }, title: `${title} again`, body: ours.body },
        ];
        result = await run({ jobs: failing, issues: others });
        expect("a stranger's issue, a pull request and other issues do not count", result, result.status === 0 && writes.length === 1 && writes[0].path === "/repos/o/r/issues");

        const filler = Array.from({ length: 100 }, (_, n) => ({ number: 100 + n, user: { login: "github-actions[bot]" }, title: "Other", body: "" }));
        result = await run({ jobs: failing, issues: [...filler, ours] });
        expect("an issue on the second page is found", result, result.status === 0 && writes[0]?.path === "/repos/o/r/issues/41/comments");

        result = await run({ jobs: [...green, job(8, "Late", "failure")], pageSize: 2 });
        expect("a failure on a later page of jobs is found", result, result.status === 0 && asked.some(path => path.endsWith("/jobs?filter=latest&per_page=100&page=3")) && writes[0]?.body.includes("`Late`: failure"));

        result = await run({ jobs: [job(9, "a `b` @team\n[x](y)", "failure")] });
        expect("a job's name stays inside its code span", result, result.status === 0 && writes[0]?.body.includes("- `` a `b` @team [x](y) ``: failure"));

        result = await run({ jobs: failing, broken: { GET: 403 } });
        expect("an HTTP error names the status and the path", result, result.status === 2 && result.output === "weekly-issue: could not run: GET /repos/o/r/actions/runs/7/jobs?filter=latest&per_page=100&page=1 -> HTTP 403\n");

        result = await run({ jobs: failing, broken: { POST: 500 } });
        expect("a failed write fails the run", result, result.status === 2 && result.output === "weekly-issue: could not run: POST /repos/o/r/issues -> HTTP 500\n");

        result = await run({ jobs: failing }, { GITHUB_TOKEN: `${token}\nx` });
        expect("a token that is no header value is not printed", result, result.status === 2 && result.output.includes("-> no answer"));

        result = await run({ jobs: [] });
        expect("a run without jobs is an unexpected answer", result, result.status === 2 && result.output.includes("the run 7 has no jobs"));

        result = await run({}, { GITHUB_TOKEN: "" });
        expect("without a token it could not run", result, result.status === 2 && result.output.includes("GITHUB_TOKEN is not set") && asked.length === 0);
    } finally {
        server.closeAllConnections();
        server.close();
    }

    // The report job waits for every other job of the weekly run.
    const workflow = readFileSync(join(root, ".github/workflows/scheduled.yml"), "utf8").replace(/\r\n/g, "\n");
    const names = [...workflow.slice(workflow.indexOf("\njobs:\n")).matchAll(/^ {2}([\w-]+):$/gm)].map(match => match[1]);
    const needs = /^ {4}needs: \[(.*)\]$/m.exec(workflow)?.[1].split(", ") ?? [];
    check("weekly-issue: the report job is last and needs all the others", names.at(-1) === "report" && needs.join() === names.slice(0, -1).join(), `jobs ${names.join()}; needs ${needs.join()}`);
}
