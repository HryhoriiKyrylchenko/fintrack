// PostToolUse hook for Edit, MultiEdit and Write (.claude/settings.json): checks the file just written for
// CRLF line endings, a UTF-8 BOM and invisible characters (zero-width spaces, direction marks).
// The repository is LF throughout (.gitattributes), except *.cmd and *.bat.
// Exit code 2 shows the finding to Claude; the edit itself has already happened.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { existsSync, readFileSync } from "node:fs";
import { dirname, extname, isAbsolute, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(join(dirname(fileURLToPath(import.meta.url)), "..", ".."));
const skipped = new Set([".png", ".jpg", ".jpeg", ".gif", ".ico", ".woff", ".woff2", ".ttf", ".pdf", ".zip", ".cmd", ".bat", ".dll", ".exe"]);

let input = {};
try { input = JSON.parse(readFileSync(0, "utf8")); } catch { process.exit(0); }
const file = input.tool_input?.file_path;
if (!file || !existsSync(file)) process.exit(0);
const rel = relative(repoRoot, resolve(file));
if (rel.startsWith("..") || isAbsolute(rel) || skipped.has(extname(file).toLowerCase())) process.exit(0);

const bytes = readFileSync(file);
const findings = [];
if (bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf) findings.push("a UTF-8 BOM at the start");
const text = bytes.toString("utf8");
const crlf = lines(text, /\r/);
if (crlf.length) findings.push(`CR (CRLF) on line(s) ${crlf.join(", ")}`);
const invisible = lines(text.replace(/^\uFEFF/, ""), /[\u200B-\u200F\u2060\uFEFF]/);
if (invisible.length) findings.push(`invisible characters on line(s) ${invisible.join(", ")}`);

if (findings.length) {
    process.stderr.write(`edit-check: ${rel.replace(/\\/g, "/")} has ${findings.join("; ")}. The repository uses LF without a BOM; fix it unless the file needs it.\n`);
    process.exit(2);
}

function lines(s, pattern) {
    const hits = [];
    s.split("\n").forEach((line, i) => { if (pattern.test(line) && hits.length < 10) hits.push(i + 1); });
    return hits;
}
