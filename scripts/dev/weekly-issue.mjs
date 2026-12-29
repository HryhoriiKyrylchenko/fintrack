// Opens or updates one GitHub issue when a job of the weekly run failed. Run by the last job of
// .github/workflows/scheduled.yml, without any AI.
//
//   node scripts/dev/weekly-issue.mjs
//
// From the environment: GITHUB_API_URL, GITHUB_SERVER_URL, GITHUB_REPOSITORY, GITHUB_RUN_ID (all set by
// GitHub) and GITHUB_TOKEN (issues: write, actions: read).
//
// Failed is every completed job of the run that did not succeed and was not skipped, so also one that ran out of
// time, which GitHub shows as cancelled. The job of this script still runs, so it is not counted. With no
// failure nothing changes: the developer closes the issue.
//
// Exit code: 0 done, 2 could not run. An error names the request and the status, never the token.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

const title = "Scheduled checks are failing";
const marker = "<!-- fintrack:weekly-checks -->";
const author = "github-actions[bot]";
const passed = ["success", "skipped", "neutral"];

try {
    await main();
} catch (error) {
    console.log(`weekly-issue: could not run: ${error.message}`);
    process.exitCode = 2;
}

async function main() {
    const repository = setting("GITHUB_REPOSITORY"), run = setting("GITHUB_RUN_ID");
    const server = setting("GITHUB_SERVER_URL");
    const base = `/repos/${repository}`;

    const jobs = [];
    for (let page = 1, total = 1; jobs.length < total; page++) {
        const path = `${base}/actions/runs/${run}/jobs?filter=latest&per_page=100&page=${page}`;
        const answer = await request("GET", path, 200);
        if (!Number.isInteger(answer?.total_count) || !Array.isArray(answer.jobs)) throw new Error(`GET ${path} -> no list of jobs`);
        if (!answer.jobs.length) break;
        jobs.push(...answer.jobs);
        total = answer.total_count;
    }
    if (!jobs.length) throw new Error(`the run ${run} has no jobs`);

    const failed = jobs.filter(job => job.status === "completed" && !passed.includes(job.conclusion));
    if (!failed.length) {
        console.log("weekly-issue: no job failed; nothing changed.");
        return;
    }

    const link = `${server}/${repository}/actions/runs/${run}`;
    const report = [
        `Failed in [this run](${link}):`,
        "",
        ...failed.map(job => `- ${code(job.name)}: ${String(job.conclusion).replace(/[^a-z_]/g, "")} ([log](${link}/job/${Number(job.id)}))`),
    ].join("\n");

    const issue = await openIssue(base);
    if (issue) {
        await request("POST", `${base}/issues/${issue}/comments`, 201, { body: report });
        console.log(`weekly-issue: ${failed.length} failed jobs; commented on issue #${issue}.`);
        return;
    }
    const body = `${marker}\nThe weekly checks (\`.github/workflows/scheduled.yml\`) failed. Later failures are added here as comments.\n`
        + `Nothing closes this issue by itself: close it when the cause is fixed.\n\n${report}\n`;
    const created = await request("POST", `${base}/issues`, 201, { title, body });
    console.log(`weekly-issue: ${failed.length} failed jobs; opened issue #${Number(created?.number)}.`);
}

// The number of the open issue of an earlier run. The repository is public: only an issue that the workflow's
// own bot created counts, and the list of issues also holds pull requests.
async function openIssue(base) {
    for (let page = 1; ; page++) {
        const path = `${base}/issues?state=open&creator=${encodeURIComponent(author)}&per_page=100&page=${page}`;
        const issues = await request("GET", path, 200);
        if (!Array.isArray(issues)) throw new Error(`GET ${path} -> no list of issues`);
        const found = issues.find(issue => !issue.pull_request && issue.user?.login === author && issue.title === title
            && typeof issue.body === "string" && issue.body.includes(marker) && Number.isInteger(issue.number));
        if (found) return found.number;
        if (issues.length < 100) return null;
    }
}

// A job's name as inline code, where GitHub reads no mention, link or markup.
function code(name) {
    const text = String(name).replace(/[\u0000-\u001F\u007F-\u009F\u2028\u2029]+/g, " ");
    const fence = "`".repeat(Math.max(0, ...(text.match(/`+/g) ?? []).map(ticks => ticks.length)) + 1);
    const pad = fence.length > 1 ? " " : "";
    return `${fence}${pad}${text}${pad}${fence}`;
}

function setting(name) {
    const value = process.env[name]?.trim();
    if (!value) throw new Error(`${name} is not set`);
    return value;
}

async function request(method, path, expected, body) {
    const api = setting("GITHUB_API_URL"), token = setting("GITHUB_TOKEN");
    let response;
    try {
        response = await fetch(`${api}${path}`, {
            method,
            headers: { accept: "application/vnd.github+json", authorization: `Bearer ${token}`, "user-agent": "weekly-issue", "x-github-api-version": "2022-11-28" },
            body: body && JSON.stringify(body),
            signal: AbortSignal.timeout(30000),
        });
    } catch (error) {
        // Only the code or the name: the message of a refused header would hold the token.
        throw new Error(`${method} ${path} -> no answer (${error.cause?.code ?? error.name})`);
    }
    if (response.status !== expected) throw new Error(`${method} ${path} -> HTTP ${response.status}`);
    try {
        return await response.json();
    } catch {
        throw new Error(`${method} ${path} -> the answer is not JSON`);
    }
}
