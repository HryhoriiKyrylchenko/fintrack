// Checks the files that differ from main (committed, uncommitted and untracked) before a change is published:
// line endings, invisible characters, trailing blanks, files that must never be committed, and added lines that
// look like a secret, an account number or the developer's own data. Run by scripts/dev/verify.ps1 and by CI.
//
//   node scripts/dev/hygiene.mjs [base]               base: a branch or commit, by default origin/main or main
//   node scripts/dev/hygiene.mjs --ci [base]          the same without the checks for the developer's own data
//   node scripts/dev/hygiene.mjs --commits <commit>   only the data checks, in each commit from the base to this one
//
// --ci leaves out the developer's e-mail address and home folder: on a runner, git and the user are not theirs.
// These two checks are local only. A flag, not the environment: a CI variable must not switch them off unasked.
// The first two forms also look at the commits up to HEAD: what one commit adds and a later one removes is published
// with the branch all the same.
//
// Exit code: 0 clean, 1 findings, 2 the check could not run. A finding names the rule and never prints a value
// that looks secret. An invented value that a test needs is let through with "hygiene: invented" on its line.
// This finds known patterns only. Whether an amount or a name is real, only a reader can tell.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { userInfo } from "node:os";
import { basename, extname } from "node:path";

const binary = new Set([".png", ".jpg", ".jpeg", ".gif", ".ico", ".woff", ".woff2", ".ttf", ".pdf", ".zip", ".dll", ".exe"]);
const forbidden = [/^local\.settings\.json$/i, /^\.env(?!\.example$)/i, /\.(?:pfx|pem|key|p12|bson|dump)$/i, /^secrets\.json$/i, /^(?:CLAUDE\.local\.md|settings\.local\.json)$/];
const allowed = "hygiene: invented";
const local = "(?:localhost|127\\.0\\.0\\.1|\\[::1\\]|[\\w.-]*example\\.(?:com|org|net))";
const secrets = [
    ["a private key", /-----BEGIN [A-Z ]*PRIVATE KEY-----/],
    ["a GitHub token", /\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,})/],
    ["an Anthropic or OpenAI key", /\bsk-[A-Za-z0-9_-]{20,}/],
    ["a cloud access key", /\b(?:AKIA|ASIA)[A-Z0-9]{16}\b/],
    ["an Azure key", /\b(?:AccountKey|SharedAccessKey|SharedAccessSignature)=(?!UseDevelopment)[A-Za-z0-9+/%=]{20,}/i],
    ["a JSON Web Token", /\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\./],
    ["a password in a connection string", new RegExp(`\\b(?:mongodb(?:\\+srv)?|https?|amqps?|postgres(?:ql)?)://[^\\s:/@"'<>{}$]+:[^\\s/@"'<>{}$]+@(?!${local})`, "i")],
    ["a MongoDB Atlas address", /\bmongodb\+srv:\/\/[^\s"']*\.mongodb\.net\b/i],
];

let findings = 0, inHistory = false, ci = false;
const notes = [];
const report = (where, what) => { findings++; console.log(`${where}: ${what}`); };

try {
    const args = process.argv.slice(2);
    const mode = ["--ci", "--commits"].includes(args[0]) ? args.shift() : null;
    // Never taken for a base: a mistyped option must not change what is checked.
    const unknown = args.find(arg => arg.startsWith("-"));
    if (unknown) throw new Error(`unknown option ${unknown}.`);
    ci = mode === "--ci";
    if (ci) notes.push("--ci: the checks for the developer's e-mail address and home folder are local only; skipped.");
    if (mode === "--commits") checkCommits(args[0] ?? "HEAD");
    else check(args[0]);
} catch (error) {
    console.error(`hygiene: ${error.message}`);
    process.exit(2);
}
if (inHistory) console.log("What a commit holds stays in the branch's history: a new commit does not remove it. Do not push; stop and tell the developer.");
for (const note of notes) console.log(`note: ${note}`);
console.log(`hygiene: ${findings} finding${findings === 1 ? "" : "s"}.`);
process.exit(findings ? 1 : 0);

function baseOf(commit, baseName) {
    process.chdir(git(["rev-parse", "--show-toplevel"]).trim());
    const base = (baseName ? [baseName] : ["origin/main", "main"]).map(name => optional(["merge-base", name, commit])).find(Boolean)?.trim();
    if (!base) throw new Error("no common commit with the base branch.");
    return base;
}

function checkCommits(last, base = baseOf(last)) {
    const personal = personalData();
    for (const commit of git(["rev-list", "--reverse", `${base}..${last}`]).split("\n").filter(Boolean)) {
        const label = `commit ${commit.slice(0, 8)}: `;
        const before = findings;
        // Merges show no patch here: what they bring in from main is public already.
        for (const file of list(["diff-tree", "-r", "--root", "--no-commit-id", "--name-only", "--no-renames", "--diff-filter=d", "-z", commit])) {
            if (isForbidden(file)) report(label + file, "this file must never be committed");
        }
        // One call per commit, not per file: the hook at the push has a time-out.
        const patch = git(["-c", "core.quotePath=false", "diff-tree", "-r", "-p", "-U0", "--root", "--no-commit-id", "--no-renames", "--no-color", "--no-ext-diff", commit]);
        for (const [number, line, file] of addedIn(patch)) for (const what of dataIn(line, personal)) report(`${label}${file}:${number}`, what);
        if (findings > before) inHistory = true;
    }
}

function isForbidden(file) {
    return forbidden.some(pattern => pattern.test(basename(file)));
}

function personalData() {
    if (ci) return { email: null, home: null };
    const email = (optional(["config", "user.email"]) ?? "").trim();
    return {
        // The no-reply address of GitHub is public by design.
        email: email && !/noreply/i.test(email) ? email.toLowerCase() : null,
        home: new RegExp(`[\\\\/](?:Users|home)[\\\\/]{1,2}${userInfo().username.replace(/[^\w]/g, "\\$&")}\\b`, "i"),
    };
}

// What in an added line must not become public.
function dataIn(line, { email, home }) {
    if (line.includes(allowed)) return [];
    const found = secrets.filter(([, pattern]) => pattern.test(line)).map(([name]) => `looks like ${name}`);
    if (hasIban(line)) found.push("looks like a real IBAN (its check digits are right)");
    if (hasCard(line)) found.push("looks like a payment card number (its check digit is right)");
    if (email && line.toLowerCase().includes(email)) found.push("the developer's e-mail address");
    if (home?.test(line)) found.push("a path in the developer's home folder");
    return found;
}

function check(baseName) {
    const base = baseOf("HEAD", baseName);

    const tracked = list(["diff", "--name-only", "--diff-filter=d", "-z", base]);
    const untracked = list(["ls-files", "--others", "--exclude-standard", "-z"]);
    const personal = personalData();

    // Trailing blanks and conflict markers of tracked files; untracked ones are checked line by line below.
    for (const line of (failing(["diff", "--check", base]) ?? "").split("\n")) {
        if (/^\S.*:\d+: /.test(line)) report(...line.match(/^(.*?:\d+): (.*)$/).slice(1));
    }

    for (const file of [...tracked, ...untracked]) {
        if (isForbidden(file)) report(file, "this file must never be committed");
        if (binary.has(extname(file).toLowerCase()) || !existsSync(file)) continue;
        const bytes = readFileSync(file);
        if (bytes.includes(0)) continue; // binary
        const isNew = untracked.includes(file);
        const text = bytes.toString("utf8");
        if (bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf && !optional(["show", `${base}:${file}`])?.startsWith("\uFEFF")) report(file, "a UTF-8 BOM");
        if (text.includes("\r") && !/\.(?:cmd|bat)$/i.test(file)) report(file, "CR line endings; the repository uses LF");

        const added = isNew ? text.split("\n").map((line, i) => [i + 1, line]) : addedLines(base, file);
        let nonAscii = 0;
        for (const [number, line] of added) {
            const where = `${file}:${number}`;
            if (/[\u200B-\u200F\u2060]|(?!^)\uFEFF/.test(line)) report(where, "an invisible character");
            if (isNew && /[ \t]\r?$/.test(line)) report(where, "trailing blanks");
            if (/[^\x00-\x7F]/.test(line)) {
                nonAscii++;
                if (/^docs\/plans\/stage-/.test(file)) report(where, 'a character above U+007F; the stage plans are ASCII only ("~", "-", "to")');
            }
            for (const what of dataIn(line, personal)) report(where, what);
        }
        if (nonAscii && !/^docs\/plans\/stage-/.test(file)) notes.push(`${file} adds ${nonAscii} line${nonAscii === 1 ? "" : "s"} with characters above U+007F; are they deliberate?`);
    }
    checkCommits("HEAD", base);
}

function addedLines(base, file) {
    return addedIn(git(["diff", "-U0", "--no-color", "--no-ext-diff", base, "--", file]));
}

// [line number, text, file] of each line that a patch adds. The counts of a hunk's header tell its lines from
// the header of the next file, which also starts with + and -.
function addedIn(patch) {
    const lines = [];
    let file = "", number = 0, removed = 0, added = 0;
    for (const line of patch.split("\n")) {
        const hunk = removed + added === 0 ? /^@@ -\d+(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/.exec(line) : null;
        if (hunk) {
            [removed, number, added] = [Number(hunk[1] ?? 1), Number(hunk[2]), Number(hunk[3] ?? 1)];
        } else if (removed > 0 && line.startsWith("-")) {
            removed--;
        } else if (added > 0 && line.startsWith("+")) {
            added--;
            lines.push([number++, line.slice(1), file]);
        } else if (removed + added === 0 && line.startsWith("+++ ")) {
            file = line.slice(4).replace(/^"?b\//, "").replace(/["\t]+$/, "");
        }
    }
    return lines;
}

function hasIban(line) {
    return [...line.matchAll(/\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?\b/g)].some(([value]) => {
        const compact = value.replace(/ /g, "");
        const digits = (compact.slice(4) + compact.slice(0, 4)).replace(/[A-Z]/g, c => String(c.charCodeAt(0) - 55));
        return BigInt(digits) % 97n === 1n;
    });
}

function hasCard(line) {
    return [...line.matchAll(/(?<![\w-])[3-6]\d{3}([ -])\d{4}\1\d{4}\1\d{4}(?![\w-])/g)].some(([value]) => {
        const digits = [...value.replace(/\D/g, "")].reverse().map(Number);
        return digits.reduce((sum, d, i) => sum + (i % 2 ? (d * 2 > 9 ? d * 2 - 9 : d * 2) : d), 0) % 10 === 0;
    });
}

function list(args) {
    return git(args).split("\0").filter(Boolean);
}

function git(args) {
    return execFileSync("git", args, { encoding: "utf8", maxBuffer: 256 * 1024 * 1024, stdio: ["ignore", "pipe", "ignore"] });
}

function optional(args) {
    try { return git(args); } catch { return null; }
}

// git diff --check exits with 2 when it finds something.
function failing(args) {
    try { return git(args); } catch (error) { return error.stdout ?? null; }
}
