// Helpers of an end-to-end check script, which may lie anywhere (the scratchpad). Everything that reaches
// the app or the database works only on the session of e2e-session.ps1. No npm package.
//
//   import { saveSettings, createBucket, addOpeningBalance, browser, equal, finish } from
//       "file:///C:/<repository>/.claude/skills/e2e-run/scripts/checks.mjs";
//   await saveSettings();
//   const id = await createBucket({ name: "Cushion", currency: "PLN" });
//   await addOpeningBalance({ bucketId: id, amount: "1234.50", currency: "PLN", occurredOn: "2026-03-02" });
//   const page = await (await browser()).page({ route: "buckets", width: 360 });
//   await page.waitText("Cushion");
//   equal("one entry", (await journal()).length, 1);
//   finish();                                     // without it the script fails

import { spawnSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { mkdirSync, readFileSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { inspect, isDeepStrictEqual } from "node:util";
import { openBrowser } from "./browser.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..", "..", "..", "..");
const apiUrl = "http://localhost:7071/api/v1/";

let passed = 0, finished = false, broken = false;
const failed = [];
const running = new Set(); // the calls of the async helpers below that have not ended

process.on("exit", () => {
    if (!finished) {
        console.log(`FAILED: the script ended without finish(), after ${passed + failed.length} checks.`);
        process.exitCode = 1;
    } else if (broken) {
        process.exitCode = 1; // also after a process.exit(0)
    }
});

// Counts the calls of an async helper that are still open, so that finish() sees a missing await.
function tracked(helper) {
    return async (...args) => {
        const call = { name: helper.name };
        running.add(call);
        try {
            return await helper(...args);
        } finally {
            running.delete(call);
        }
    };
}

// ---- Checks

// Passes only when the condition is true itself. A function is called, and what it throws is a failure.
export function check(name, condition, detail = "") {
    let result = condition;
    try {
        if (typeof condition === "function") result = condition();
    } catch (error) {
        return record(name, false, `threw ${error.stack ?? error}`);
    }
    return record(name, result === true, result === true ? "" : `the condition is ${show(result)}. ${show(detail)}`);
}

// Deep, strict equality. undefined on either side is a failure. A function as `actual` is called.
export function equal(name, actual, expected) {
    let value = actual;
    try {
        if (typeof actual === "function") value = actual();
    } catch (error) {
        return record(name, false, `threw ${error.stack ?? error}`);
    }
    const same = value !== undefined && expected !== undefined && !(value instanceof Promise) && isDeepStrictEqual(value, expected);
    return record(name, same, same ? "" : `expected ${show(expected)}\n     actual   ${show(value)}`);
}

export function finish() {
    finished = true;
    opened?.close(); // also removes the profile; the script ends when it is done
    const count = passed + failed.length;
    broken = running.size > 0 || count === 0 || failed.length > 0;
    if (failed.length > 0) {
        console.log(`${failed.length} of ${count} checks FAILED:\n${failed.map(name => `  ${name}`).join("\n")}`);
    }
    if (running.size > 0) {
        console.log(`FAILED: finish() was called while ${[...running].map(call => call.name).join(", ")} still ran: await it.`);
        // What is still open may start a browser that nobody closes: end the script then.
        setTimeout(() => process.exit(1), 30_000).unref();
    } else if (count === 0) {
        console.log("FAILED: no checks ran.");
    } else if (failed.length === 0) {
        console.log(`${count} checks, all passing`);
    }
    process.exitCode = broken ? 1 : 0;
}

function record(name, ok, detail) {
    if (finished) { // too late to be counted, whatever it says
        broken = true;
        process.exitCode = 1;
        console.log(`FAIL ${name}\n     recorded after finish(): await what records it. ${detail}`);
        return ok;
    }
    if (ok) {
        passed++;
        console.log(`ok   ${name}`);
    } else {
        failed.push(name);
        console.log(`FAIL ${name}\n     ${detail}`);
    }
    return ok;
}

function show(value) {
    return typeof value === "string" ? value : inspect(value, { depth: null, breakLength: 160, maxStringLength: null, maxArrayLength: null });
}

// ---- The session

let current;

// The session of e2e-session.ps1, after its status says that its app runs and answers.
export function session() {
    if (!current) {
        let read;
        try {
            read = JSON.parse(readFileSync(join(repoRoot, ".claude/state/e2e-session.json"), "utf8"));
        } catch (error) {
            throw new Error(`No end-to-end session (e2e-session.ps1 start): ${error.message}`);
        }
        if (!/^fintrack_e2e_[a-z0-9_]+$/.test(read.database)) {
            throw new Error(`The session names "${read.database}", which is no end-to-end database.`);
        }
        const status = spawnSync("pwsh", ["-NoProfile", "-NonInteractive", "-File", join(here, "e2e-session.ps1"), "status"], { encoding: "utf8" });
        if (status.status !== 0) {
            throw new Error(`The app of the session does not run:\n${status.stdout}${status.stderr}${status.error?.message ?? ""}`);
        }
        current = read;
    }
    try {
        process.kill(current.processId, 0);
    } catch {
        throw new Error("The app of the session has ended.");
    }
    return current;
}

// ---- The Api. Amounts stay strings, as the Api sends them.

export const api = tracked(async function api(method, path, body) {
    session();
    const url = new URL(path.replace(/^\/+/, ""), apiUrl);
    if (!url.href.startsWith(apiUrl)) throw new Error(`The path is relative to /api/v1: ${path}`);
    const response = await fetch(url, {
        method,
        headers: body === undefined ? {} : { "Content-Type": "application/json" },
        body: body === undefined || typeof body === "string" ? body : JSON.stringify(body),
        signal: AbortSignal.timeout(90_000),
    });
    const text = await response.text();
    let json;
    try {
        json = text ? JSON.parse(text) : undefined;
    } catch {
        json = undefined;
    }
    return { status: response.status, code: json?.code, params: json?.params, json, text };
});

// A version 7 UUID: 48 bits of the time in milliseconds, then random.
export function newId() {
    const bytes = randomBytes(16);
    bytes.writeUIntBE(Date.now(), 0, 6);
    bytes[6] = (bytes[6] & 0x0f) | 0x70;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    return bytes.toString("hex").replace(/^(.{8})(.{4})(.{4})(.{4})/, "$1-$2-$3-$4-");
}

export function money(amount, currency) {
    if (typeof amount !== "string" || !/^-?\d+(\.\d+)?$/.test(amount)) {
        throw new Error(`An amount is a string such as "1234.50", not ${typeof amount} ${amount}.`);
    }
    if (!/^[A-Z]{3}$/.test(currency)) throw new Error(`Not a currency code: ${currency}`);
    return { amount, currency };
}

// ---- Seeds. Each is a check of its own.

export const saveSettings = tracked(async function saveSettings({ reportingCurrency = "PLN", timeZone = "Europe/Warsaw", locale = "pl-PL", ...rest } = {}) {
    await accepted(`settings ${reportingCurrency} ${timeZone} ${locale}`, "PUT", "settings", { reportingCurrency, timeZone, locale, ...rest });
});

export const createBucket = tracked(async function createBucket({ id = newId(), name, currency, kind = "Savings", profile }) {
    await accepted(`bucket ${name} (${currency})`, "POST", "buckets", { id, name, currency, kind, profile });
    return id;
});

export const addOpeningBalance = tracked(async function addOpeningBalance({ id = newId(), bucketId, amount, currency, occurredOn }) {
    const body = { id, amount: money(amount, currency), occurredOn, bucketId };
    await accepted(`opening balance ${amount} ${currency} on ${occurredOn}`, "POST", "journal/opening-balances", body);
    return id;
});

async function accepted(name, method, path, body) {
    const answer = await api(method, path, body);
    check(name, answer.status === 204, `${answer.status} ${answer.text}`);
}

// Every entry of the journal, newest first, over all pages. query: more parameters, such as { bucketId }.
export const journal = tracked(async function journal(query = {}) {
    const entries = [];
    let cursor = null;
    do {
        const parameters = new URLSearchParams({ ...query, limit: "200", ...(cursor ? { cursor } : {}) });
        const answer = await api("GET", `journal?${parameters}`);
        if (answer.status !== 200 || !Array.isArray(answer.json?.entries)) {
            throw new Error(`The journal answered ${answer.status} ${answer.text}`);
        }
        entries.push(...answer.json.entries);
        cursor = answer.json.nextCursor ?? null;
    } while (cursor);
    return entries;
});

// ---- What is stored

// The documents of a collection of the session's database, as relaxed EJSON. A filter is EJSON too:
// { _id: { $uuid: "..." } }.
export function stored(collection, filter = {}) {
    const { database, mongo } = session();
    const script = `print(EJSON.stringify(db.getSiblingDB(${JSON.stringify(database)}).getCollection(${JSON.stringify(collection)})`
        + `.find(EJSON.parse(${JSON.stringify(JSON.stringify(filter))})).toArray()))`;
    const run = spawnSync("mongosh", [mongo, "--quiet", "--norc", "--eval", script], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
    if (run.status !== 0) throw new Error(`mongosh failed: ${run.error?.message ?? ""}${run.stdout}${run.stderr}`);
    return JSON.parse(run.stdout);
}

// ---- The browser

let opened;

// A browser for pages of the session's Web app; see browser.mjs. finish() closes it.
export const browser = tracked(async function browser() {
    session();
    opened ??= openBrowser();
    return opened;
});

// Screenshots of a route at each width and theme, each a check that the page showed `wait` without a fault.
// Returns the files. click: texts to click after the wait, in order.
export const shots = tracked(async function shots(route, { dir, name = route.replace(/[^A-Za-z0-9]+/g, "-") || "overview", wait, click = [],
    widths = [360, 1280], themes = ["light", "dark"], height = 800 } = {}) {
    if (!dir || !wait) throw new Error("shots needs dir and wait (a text that shows the page is there).");
    mkdirSync(dir, { recursive: true });
    const files = [];
    for (const width of widths) {
        for (const theme of themes) {
            const page = await (await browser()).page({ route, width, height, theme, fresh: true });
            await page.waitText(wait);
            for (const text of click) await page.click(text);
            await new Promise(done => setTimeout(done, 800));
            const file = join(dir, `${name}-${width}-${theme}.png`);
            await page.shot(file);
            check(`page ${name} ${width} ${theme} without a fault`, page.exceptions.length === 0 && !(await page.errorVisible()), page.exceptions.join("\n"));
            await page.close();
            files.push(file);
        }
    }
    return files;
});

// One PNG with every image and its name: phone widths narrow, others at half of 1280.
export const sheet = tracked(async function sheet(files, out) {
    if (files.length === 0) throw new Error("No images for a sheet.");
    const cells = files.map(file => {
        const data = readFileSync(file);
        const width = data.readUInt32BE(16); // the width in the header of a PNG
        return `<figure style="margin:0;background:#fff;width:${width < 600 ? width : 640}px">`
            + `<figcaption>${basename(file)}</figcaption><img style="width:100%;display:block" src="data:image/png;base64,${data.toString("base64")}"></figure>`;
    });
    const html = `<body style="margin:0;padding:6px;background:#c2185b;display:flex;flex-wrap:wrap;gap:6px;align-items:flex-start;font:12px sans-serif">${cells.join("")}</body>`;
    opened ??= openBrowser(); // images only: no session is needed
    const page = await opened.page({ route: "about:blank", width: 1320, height: 200 });
    await page.eval(`(async () => { document.open(); document.write(${JSON.stringify(html)}); document.close();`
        + ` await Promise.all([...document.images].map(image => image.decode())); })()`);
    await page.shot(out, { full: true });
    await page.close();
    return out;
});
