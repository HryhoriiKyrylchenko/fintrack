// A headless Edge or Chrome driven through the DevTools Protocol, for screenshot.mjs and checks.mjs.
// No npm package. The browser comes from BROWSER_PATH, or the usual Edge or Chrome install location.
//
// Usage:
//   const browser = openBrowser();                                  // one browser, many pages
//   const page = await browser.page({ route: "settings", width: 360, theme: "dark" });
//   await page.waitText("Reporting currency");
//   await page.text();                    // text of .mud-main-content, white space collapsed
//   await page.click("Save");             // innermost visible element with exactly that text
//   await page.type("Amount in PLN", "10,5");
//   await page.openList("Reporting currency", { at: "end" });      // { rows, unreachable }
//   await page.shot("C:/.../settings.png");
//   page.exceptions; await page.errorVisible();                     // faults of the page
//   await page.close(); await browser.close();

import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const appUrl = "http://localhost:5180/";
const running = new Set(); // every browser process of this script, so that none outlives it
process.on("exit", () => stopAll());

// Stops every browser this script started (their profiles are removed by close()).
export function stopAll() {
    for (const child of running) child.kill();
    running.clear();
}

export function openBrowser() {
    const executable = process.env.BROWSER_PATH ?? [
        "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
        "C:/Program Files/Microsoft/Edge/Application/msedge.exe",
        "C:/Program Files/Google/Chrome/Application/chrome.exe",
        "/usr/bin/google-chrome",
        "/usr/bin/chromium",
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    ].find(existsSync);
    if (!executable) {
        throw new Error("No Edge or Chrome found; set BROWSER_PATH.");
    }

    // The language is a start option of the browser, so each language has a browser of its own.
    const instances = new Map();
    const instance = (lang) => {
        if (!instances.has(lang)) {
            instances.set(lang, launch(executable, lang));
        }
        return instances.get(lang);
    };

    return {
        // route: a path of the Web app, or a full URL. null for theme, lang or timezone leaves the browser's own.
        // fresh: a storage of its own, as for a first visit. timeout: seconds that the waits take at most.
        async page({ route = "", width = 1280, height = 800, theme = "light", lang = "pl-PL", timezone = "Europe/Warsaw",
            touch = width < 600, fresh = false, timeout = 60 } = {}) {
            const { cdp: connected } = instance(lang);
            return openPage(await connected, { url: new URL(route, appUrl).href, width, height, theme, timezone, touch, fresh, timeout });
        },
        async close() {
            for (const { child, profile, cdp } of instances.values()) {
                (await cdp.catch(() => null))?.close();
                child.kill();
                running.delete(child);
                await sleep(500);
                try {
                    rmSync(profile, { recursive: true, force: true });
                } catch {
                    // The browser may still hold files for a moment; the folder is in the temp directory.
                }
            }
            instances.clear();
        },
    };
}

function launch(executable, lang) {
    const profile = mkdtempSync(join(tmpdir(), "fintrack-shot-"));
    const flags = [
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--no-default-browser-check",
        "--remote-debugging-port=0",
        `--user-data-dir=${profile}`,
    ];
    if (lang) {
        flags.push(`--lang=${lang}`, `--accept-lang=${lang}`);
    }

    const child = spawn(executable, flags, { stdio: ["ignore", "ignore", "pipe"] });
    running.add(child);
    const endpoint = new Promise((resolve, reject) => {
        let output = "";
        child.stderr.on("data", (chunk) => {
            output += chunk;
            const match = output.match(/DevTools listening on (ws:\/\/\S+)/);
            if (match) {
                resolve(match[1]);
            }
        });
        child.on("exit", (code) => reject(new Error(`The browser exited (${code}).`)));
    });

    const cdp = endpoint.then(async (url) => {
        const ws = new WebSocket(url);
        await new Promise((resolve, reject) => {
            ws.onopen = resolve;
            ws.onerror = reject;
        });
        return connect(ws);
    });

    return { child, profile, cdp };
}

function connect(ws) {
    let nextId = 1;
    const pending = new Map();
    const listeners = new Map(); // by session
    ws.onmessage = (event) => {
        const message = JSON.parse(event.data);
        if (message.id && pending.has(message.id)) {
            const { resolve, reject } = pending.get(message.id);
            pending.delete(message.id);
            message.error ? reject(new Error(`${message.error.message} (${message.error.code})`)) : resolve(message.result);
        } else if (message.method) {
            const listener = listeners.get(message.sessionId);
            if (typeof listener === "function") {
                listener(message);
            }
        }
    };

    return {
        send(method, params = {}, sessionId = undefined) {
            const id = nextId++;
            ws.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
            return new Promise((resolve, reject) => pending.set(id, { resolve, reject }));
        },
        listen(sessionId, listener) {
            listeners.set(sessionId, listener);
        },
        close() {
            ws.close();
        },
    };
}

async function openPage(cdp, { url, width, height, theme, timezone, touch, fresh, timeout }) {
    const context = fresh ? (await cdp.send("Target.createBrowserContext")).browserContextId : undefined;
    const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank", ...(context ? { browserContextId: context } : {}) });
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    const send = (method, params = {}) => cdp.send(method, params, sessionId);
    const exceptions = [];
    cdp.listen(sessionId, ({ method, params }) => {
        if (method === "Runtime.exceptionThrown") {
            const details = params.exceptionDetails;
            exceptions.push(details.exception?.description ?? details.text);
        }
    });

    await send("Page.enable");
    await send("Runtime.enable");
    await send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: width < 600 });
    if (touch) {
        await send("Emulation.setTouchEmulationEnabled", { enabled: true });
    }
    if (theme) {
        await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: theme }] });
    }
    if (timezone) {
        await send("Emulation.setTimezoneOverride", { timezoneId: timezone });
    }
    await send("Page.navigate", { url });

    const run = (expression) => send("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
    // The value, or undefined; a thrown exception does not show. For the waits, and for screenshot.mjs --eval.
    const value = async (expression) => (await run(expression)).result?.value;
    const strict = async (expression) => {
        const { result, exceptionDetails } = await run(expression);
        if (exceptionDetails) {
            throw new Error(`In the page: ${exceptionDetails.exception?.description ?? exceptionDetails.text}`);
        }
        return result?.value;
    };
    const call = (action, ...args) => strict(`(${action})(...${JSON.stringify(args)})`);

    let touching = touch;
    async function tap(x, y) {
        if (!touching) {
            await send("Emulation.setTouchEmulationEnabled", { enabled: true });
            touching = true;
        }
        await send("Input.dispatchTouchEvent", { type: "touchStart", touchPoints: [{ x, y }] });
        await sleep(60);
        await send("Input.dispatchTouchEvent", { type: "touchEnd", touchPoints: [] });
        await sleep(1100);
    }

    async function press(x, y) {
        if (touching) {
            return tap(x, y);
        }
        for (const type of ["mousePressed", "mouseReleased"]) {
            await send("Input.dispatchMouseEvent", { type, x, y, button: "left", clickCount: 1 });
        }
        await sleep(900);
    }

    async function waitText(text) {
        const deadline = Date.now() + timeout * 1000;
        while (Date.now() < deadline) {
            if (await value(`document.body && document.body.innerText.includes(${JSON.stringify(text)})`)) {
                return;
            }
            await sleep(250);
        }
        throw new Error(`Timed out waiting for "${text}".`);
    }

    // Clicks the innermost visible element whose text or aria-label is exactly that text (a button, a link,
    // a list option, a field label), waiting until one appears. While a dialog is open only its elements
    // and an open popover's count, as only they can be reached.
    async function click(text) {
        const deadline = Date.now() + timeout * 1000;
        let clicked = false;
        while (!clicked && Date.now() < deadline) {
            clicked = await value(`(() => {
                const wanted = ${JSON.stringify(text)};
                const matches = [...document.querySelectorAll("body *")]
                    .filter(element => element.offsetParent !== null
                        && (element.innerText?.trim() === wanted || element.getAttribute("aria-label") === wanted));
                // An open dialog covers the page, so only its elements, and an open popover's (a select's
                // list is rendered outside the dialog), can be pressed then, as for a person.
                const dialog = [...document.querySelectorAll('[role="dialog"]')].filter(element => element.offsetParent !== null).pop();
                const reachable = dialog
                    ? matches.filter(element => dialog.contains(element) || element.closest(".mud-popover-open"))
                    : matches;
                const target = reachable.find(element => ![...element.children].some(child => reachable.includes(child)));
                if (!target) return false;
                for (const type of ["mousedown", "mouseup", "click"]) {
                    target.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true, view: window }));
                }
                return true;
            })()`);
            if (!clicked) {
                await sleep(250);
            }
        }
        if (!clicked) {
            throw new Error(`Nothing to click with the text "${text}".`);
        }
        await sleep(500);
    }

    // Focuses the input of the field with that label, selects what is in it and types the text.
    async function type(label, text) {
        const focused = await value(`(() => {
            const label = [...document.querySelectorAll("label")].find(element => element.innerText.trim().replace(/[*]$/, "") === ${JSON.stringify(label)});
            const input = label && (document.getElementById(label.htmlFor) ?? label.closest(".mud-input-control")?.querySelector("input"));
            if (!input) return false;
            input.focus();
            input.select();
            return true;
        })()`);
        if (!focused) {
            throw new Error(`No field labelled "${label}".`);
        }
        await send("Input.insertText", { text });
        await sleep(800);
    }

    // Opens the select with that label, with the field scrolled to `at` ("start", "center" or "end"), and
    // scrolls its list from top to end. rows: the text of each row. unreachable: the rows that could not be
    // hit at any scroll position, with what was there instead. The list stays open.
    async function openList(label, { at = "center" } = {}) {
        const point = await call(async (label, at) => {
            const found = [...document.querySelectorAll("label")].find(e => e.innerText.trim().replace(/[*]$/, "") === label);
            const control = found?.closest(".mud-input-control");
            if (!control) throw new Error(`No field labelled "${label}".`);
            control.scrollIntoView({ block: at });
            if (at === "end") window.scrollBy(0, 80);
            await new Promise(r => setTimeout(r, 500));
            const box = (control.querySelector(".mud-input-slot, .mud-input-control-input-container") ?? control).getBoundingClientRect();
            const x = box.left + box.width / 2, y = box.top + box.height / 2;
            const hit = document.elementFromPoint(x, y);
            const covered = hit && control.contains(hit) ? null : hit ? (hit.tagName.toLowerCase() + " " + (hit.getAttribute("class") ?? "")).trim() : "off screen";
            return { x, y, covered };
        }, label, at);
        await press(point.x, point.y);

        return call(async (label, covered) => {
            const sleep = ms => new Promise(r => setTimeout(r, ms));
            const list = document.querySelector(".mud-popover-open");
            const items = [...(list?.querySelectorAll(".mud-list-item") ?? [])];
            if (items.length === 0) throw new Error(`The field "${label}" did not open a list${covered ? `; at its place is ${covered}` : ": is it a select?"}`);
            const scroller = [list, ...list.querySelectorAll("*")].find(e => e.scrollHeight > e.clientHeight + 2 && /auto|scroll/.test(getComputedStyle(e).overflowY));
            const describe = element => {
                if (!element) return "off screen";
                let layer = element;
                while (layer.parentElement && !/fixed|sticky/.test(getComputedStyle(layer).position)) layer = layer.parentElement;
                const named = layer === document.documentElement ? element : layer;
                return (named.tagName.toLowerCase() + " " + (named.getAttribute("class") ?? "")).trim();
            };
            const reached = new Set(), cover = new Map();
            const end = scroller ? scroller.scrollHeight - scroller.clientHeight : 0;
            for (let top = 0; ; top += 16) {
                if (scroller) scroller.scrollTop = Math.min(top, end);
                await sleep(30);
                const frame = list.getBoundingClientRect();
                items.forEach((item, index) => {
                    const box = item.getBoundingClientRect();
                    const x = box.left + box.width / 2, y = box.top + box.height / 2;
                    if (y < frame.top || y > frame.bottom) return;
                    const hit = document.elementFromPoint(x, y);
                    if (hit && item.contains(hit)) reached.add(index);
                    else cover.set(index, describe(hit));
                });
                if (top >= end) break;
            }
            if (scroller) scroller.scrollTop = 0;
            const rows = items.map(item => item.innerText.replace(/\s+/g, " ").trim());
            return {
                rows,
                unreachable: rows.flatMap((text, index) => reached.has(index) ? [] : [{ text, coveredBy: cover.get(index) ?? "outside the list's box" }]),
            };
        }, label, point.covered);
    }

    return {
        exceptions,
        waitText,
        click,
        type,
        tap,
        openList,
        eval: strict,
        value,
        async text(selector = ".mud-main-content") {
            return call((selector) => {
                const element = document.querySelector(selector);
                if (!element) throw new Error(`Nothing matches "${selector}".`);
                return element.innerText.replace(/\s+/g, " ").trim();
            }, selector);
        },
        errorVisible: () => strict(`(() => { const e = document.querySelector("#blazor-error-ui"); return !!e && getComputedStyle(e).display !== "none"; })()`),
        // full: the whole page, not only the window.
        async shot(file, { full = false } = {}) {
            if (full) {
                const tall = await strict("Math.ceil(document.documentElement.scrollHeight)");
                await send("Emulation.setDeviceMetricsOverride", { width, height: Math.max(height, tall), deviceScaleFactor: 1, mobile: width < 600 });
                await sleep(300);
            }
            const { data } = await send("Page.captureScreenshot", { format: "png" });
            writeFileSync(file, Buffer.from(data, "base64"));
        },
        async close() {
            await cdp.send("Target.closeTarget", { targetId });
            if (context) {
                await cdp.send("Target.disposeBrowserContext", { browserContextId: context });
            }
        },
    };
}

export function sleep(milliseconds) {
    return new Promise((resolve) => setTimeout(resolve, milliseconds));
}
