// Screenshot helper for checking UI steps by hand (plan 1a D16): Node.js and a Chromium browser
// (Edge or Chrome), driven through the DevTools Protocol. No npm package.
//
// Usage:
//   node .claude/skills/e2e-run/scripts/screenshot.mjs --url http://localhost:5180/ --out shot.png
//        [--width 360] [--height 800] [--theme light|dark] [--lang pl-PL] [--timezone Europe/Warsaw]
//        [--wait "text on the page"] [--click "button text"] [--then-wait "text"] [--eval "js expression"]
//        [--timeout 60]
//
// --width below 600 emulates a phone (DevTools device metrics, so widths under the browser's
// minimum window size work). --theme sets prefers-color-scheme; the app follows it when no theme
// was chosen (each run uses a fresh browser profile). --lang sets the browser's language, --timezone
// its time zone. --click presses the innermost visible element whose text or aria-label is exactly that text (inside the open
// dialog or popover when a dialog is open), after
// --wait; several steps are separated by ">>" ("Reporting currency >> Euro (EUR) >> Save"), and a
// step "type:Label=text" types into the field with that label. --eval prints the value of a JavaScript expression after all waits.
// The browser comes from BROWSER_PATH, or the usual Edge or Chrome install location.

import { openBrowser, sleep } from "./browser.mjs";

const args = parseArgs(process.argv.slice(2));
if (!args.url || !args.out) {
    console.error("Usage: node .claude/skills/e2e-run/scripts/screenshot.mjs --url <url> --out <file.png> [options]; see the comment at the top.");
    process.exit(1);
}

const width = Number(args.width ?? 1280);
const height = Number(args.height ?? 800);
const browser = openBrowser();

try {
    await run();
} catch (error) {
    console.error(error.message);
    process.exitCode = 1;
} finally {
    await browser.close();
}

async function run() {
    // What is not given stays the browser's own (null), and a phone width emulates no touch.
    const page = await browser.page({
        route: args.url,
        width,
        height,
        theme: args.theme ?? null,
        lang: args.lang ?? null,
        timezone: args.timezone ?? null,
        touch: false,
        timeout: Number(args.timeout ?? 60),
    });

    if (args.wait) {
        await page.waitText(args.wait);
    }

    // The steps of --click, in order; "type:Label=text" types into the field labelled Label.
    for (const step of (args.click ?? "").split(">>").map((text) => text.trim()).filter(Boolean)) {
        if (step.startsWith("type:")) {
            const spec = step.slice("type:".length);
            const separator = spec.indexOf("=");
            await page.type(spec.slice(0, separator).trim(), spec.slice(separator + 1));
            continue;
        }
        await page.click(step);
    }

    if (args["then-wait"]) {
        await page.waitText(args["then-wait"]);
    }

    // Let fonts, transitions and the last render settle.
    await sleep(800);

    if (args.eval) {
        console.log(JSON.stringify(await page.value(args.eval)));
    }

    await page.shot(args.out);
    console.log(`Saved ${args.out} (${width}x${height}${args.theme ? ", " + args.theme : ""}).`);
}

function parseArgs(list) {
    const parsed = {};
    for (let index = 0; index < list.length; index += 2) {
        if (!list[index].startsWith("--") || index + 1 >= list.length) {
            fail(`Unexpected argument "${list[index]}".`);
        }
        parsed[list[index].slice(2)] = list[index + 1];
    }
    return parsed;
}

function fail(message) {
    throw new Error(message);
}
