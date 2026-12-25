// PreToolUse hook for Bash and PowerShell (.claude/settings.json): blocks commands that are known to be wrong
// in this repository. Exit code 2 blocks the call, and Claude reads the reason from stderr.
// Rules are deliberately narrow: a false block costs a turn, a missed one costs what the rule protects.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(join(dirname(fileURLToPath(import.meta.url)), "..", ".."));

// The local database `fintrack` holds the developer's real data, and so does a copy of it: restored by
// backup-local.ps1 (fintrack_restored_<yyyy-MM-dd_HHmm>) or under any other name. So only the names of
// throwaway databases are let through: e2e runs and the prefixes of the test fixtures (tests/**/*Fixture.cs).
// A new fixture prefix is added here. Paths and namespaces are spelled `FinTrack`. A filter may name several
// at once, `/^fintrack_(it|budget)_/`, when every one of them is a throwaway prefix.
const prefix = "(?:e2e|it|budget|accounts|api|tools)";
const throwawayName = `fintrack_(?:${prefix}|\\((?:\\?:)?${prefix}(?:\\|${prefix})*\\))(?![A-Za-z0-9])`;
const throwaway = new RegExp(`(?<![\\w-])${throwawayName}`);
const realDatabase = new RegExp(`(?<![\\w-])(?!${throwawayName})fintrack(?![A-Za-z0-9-])`);
// The start of a filter that keeps throwaway names: /^fintrack_it_/, "^fintrack_it_" (a $regex or grep),
// startsWith("fintrack_it_"), === "fintrack_it_1".
const throwawayFilter = new RegExp(`(?:/\\^|["']\\^|startsWith\\(\\s*\\\\*["'\`]|(?<![!=])===?\\s*\\\\*["'\`])${throwawayName}`);
// A command that only looks a tool up or prints text, so a tool's name in it does not run the tool.
const looksUp = /^\s*(?:\$\w{1,80}\s{0,9}=\s{0,9})?(?:grep|rg|which|where|where\.exe|command\s+-v|Get-Command|gcm|Select-String|sls|ls|cat|echo|printf|Write-Host|Write-Output)(?=\s|$)/i;
// mongosh [options] [host[:port]/]<name>
const shellName = /(?<=^|[\s;&|({/\\"'=])mongosh(?:\.exe)?["']?(?:[ \t]{1,9}--(?:quiet|norc|(?:host|port)[ \t]{1,9}[^\s"']{1,200}|\w{1,40}=\S{1,300})){0,9}[ \t]{1,9}["']?(?:[\w.-]{1,200}(?::\d{1,5})?\/)?([A-Za-z][\w-]*)["']?(?=[\s?;&|)}"']|$)/g;
const dumpTool = /(?<=^|[\s;&|({/\\"'=])mongo(dump|restore|import|export)(?:\.exe)?(?![\w.-])["']?/g;
const serverDatabase = /^(?:admin|config|local|test)$/;
const throwawayDatabase = /Mongo__DatabaseName\s*=\s*['"]?fintrack_e2e_\w+/;

let input = {};
try { input = JSON.parse(readFileSync(0, "utf8")); } catch { process.exit(0); }
const command = String(input.tool_input?.command ?? "");
// A crash would exit 1, which Claude Code treats as "let it run": fail closed instead. The guard can still
// be fixed with the Edit tool, which it does not watch.
let reason;
try {
    reason = check(command, input.cwd ?? process.cwd(), currentBranch);
} catch (error) {
    reason = `the guard itself failed (${error?.message ?? error}); fix .claude/hooks/bash-guard.mjs and run node .claude/hooks/test-hooks.mjs.`;
}
if (reason) {
    process.stderr.write(`Blocked by .claude/hooks/bash-guard.mjs: ${reason}\n`);
    process.exit(2);
}

// Returns the reason to block, or null. Exported shape kept simple so test-hooks.mjs can run it as a process.
function check(cmd, cwd, branchOf) {
    // git and gh never reach MongoDB, and their messages may name the tools and the database in prose.
    const database = checkDatabase(withoutGit(cmd, input.tool_name === "PowerShell"), cwd);
    if (database) return database;
    // As an MSBuild property (-p:, /p:, --property:) or an environment variable set at the start of a
    // command; the bare words in a commit message or an echo are fine.
    if (/([-/]p:|--?property:)NuGetAudit\s*=\s*false|\$env:NuGetAudit\s*=|(^|[;&|]\s*|\bexport\s+)NuGetAudit=false(\s|$)/im.test(cmd)) {
        return "never switch off NuGet audit. A new advisory is fixed on its own branch first; stop and tell the developer.";
    }
    if (/\bdotnet\s+(build|test|restore|publish|run|pack)\b[^|;&\n]{0,400}\s-q(\s|$)/.test(cmd)) {
        return "`dotnet build -q` means --question, not quiet. Use `-v q`.";
    }
    if (/\b(cat|head|tail|less|more|type|bat|Get-Content|gc|sed|awk|grep|rg|Select-String|sls)\b[^|;&\n]*\blocal\.settings\.json\b/i.test(cmd)) {
        return "local.settings.json holds secrets and connection strings; do not read it. Use local.settings.example.json for its shape.";
    }
    if (/\b(python3?|py)(\.exe)?(\s+-[IuBE]+)*\s+(-c\b|-(\s|$))/.test(cmd) || /\b(python3?|py)(\.exe)?\b[^|;&\n]*<</.test(cmd)) {
        return "no inline Python here (`python -` hangs waiting for input). Write the script to the scratchpad with the Write tool and run `python -I <file>`.";
    }
    if (/\bdotnet\s/.test(cmd) && !inside(cwd, repoRoot) && !mentionsRepo(cmd)) {
        return `run dotnet from the repository (${repoRoot}); outside it global.json does not apply and a newer SDK is picked.`;
    }
    for (const push of cmd.match(/\bgit\s+push\b[^|;&\n]*/g) ?? []) {
        const args = push.split(/\s+/).slice(2);
        if (args.some(a => a === "-f" || a.startsWith("--force") || a.startsWith("+"))) {
            return "no force push. Replacing commits on the remote needs the developer's explicit request.";
        }
        if (args.some(a => /^(main|HEAD:main|[^-][^:]*:main|refs\/heads\/main)$/.test(a)) || (!args.some(a => !a.startsWith("-") && a !== "origin") && branchOf(cwd) === "main")) {
            return "`main` is protected: push the step's branch and open a pull request.";
        }
    }
    return null;
}

function checkDatabase(cmd, cwd) {
    const realData = "the database `fintrack` and its restored copies (`fintrack_restored_*`) hold the developer's real data; Claude never reads, writes or drops them. Use a throwaway `fintrack_e2e_*` database (skill e2e-run); anything on the real data the developer runs themselves.";
    const lines = cmd.replace(/[\\`]\r?\n/g, " "); // continued lines
    const ran = commandsRun(lines);
    const mentioned = /(^|[\s;&|({/\\])(mongosh|mongo|mongodump|mongorestore|mongoimport|mongoexport)(\.exe)?(["'\s;&|)}]|$)/.test(cmd);
    const quoted = /["']mongo(?:sh|dump|restore|import|export)?(?:\.exe)?["'\s]/.test(ran.join("\n")); // bash -c "mongosh ..."
    if (mentioned || quoted) {
        if (realDatabase.test(cmd)) return realData;
        const reach = reachesOtherDatabases(lines, ran.join("\n")) ?? dumpsOtherDatabases(lines, ran);
        if (reach) return reach;
        for (const script of cmd.match(/[^\s'"]{1,400}\.[cm]?js\b/g) ?? []) {
            let text;
            try { text = readFileSync(resolve(cwd, script), "utf8"); } catch { continue; /* not a readable file: nothing to check */ }
            const found = realDatabase.test(text) ? realData : reachesOtherDatabases(text, text);
            if (found) return `${found} (in ${script})`;
        }
    }
    const startsApi = /\brun-local\.ps1\b/.test(cmd) || /\bfunc(\.exe)?\s+(host\s+)?start\b/.test(cmd)
        || (/\bdotnet\s+run\b/.test(cmd) && (/FinTrack\.Api\b/.test(cmd) || inside(cwd, join(repoRoot, "src", "Api"))));
    if (startsApi && !throwawayDatabase.test(cmd)) {
        return "starting the Api without a throwaway database would open the real `fintrack` (local.settings.json). Set `$env:Mongo__DatabaseName = 'fintrack_e2e_<phase>_step<NN>'` in the same command (skill e2e-run).";
    }
    if (/\bFinTrack\.Tools\b/.test(cmd)) {
        if (realDatabase.test(cmd)) return realData;
        const name = /\s--database(?:\s+|=)["']?([\w-]+)/.exec(cmd)?.[1];
        if (name && !throwaway.test(name)) return notThrowaway(name);
    }
    if (/\bbackup-local\.ps1\b/.test(cmd)) {
        // PowerShell also takes a shortened parameter name (-Target).
        const name = /\s-Ta[a-z]*(?:\s+|:\s*)["']?([\w-]+)/i.exec(cmd)?.[1];
        if (name && !throwaway.test(name)) {
            return `restoring into \`${name}\` may replace the developer's real data or a copy of it; only the developer does that. Restore into a \`fintrack_e2e_*\` database.`;
        }
    }
    return null;
}

function notThrowaway(name) {
    return `\`${name}\` is not the name of a throwaway database, so it may be a copy of the developer's real data. Use a \`fintrack_e2e_*\` database (skill e2e-run).`;
}

// The commands of a text, without those that only look something up (what "$(...)" runs in them is kept).
function commandsRun(text) {
    const { parts, closed } = splitCommands(text, 0, input.tool_name === "PowerShell", false);
    return closed ? parts.flatMap(part => looksUp.test(part.text) ? part.nested : [part.text]) : [text];
}

// The text of a command or a mongosh script, and the part of it that is run: a database named literally that is
// no throwaway, or databases picked by a filter that does not keep to throwaway names. Returns the reason to
// block, or null.
function reachesOtherDatabases(text, ran) {
    // Repeats have an upper limit: without one, a very long command takes longer than the hook's time-out,
    // and a hook that times out lets the command through.
    const named = (where, pattern) => [...where.matchAll(pattern)].map(match => match[1]);
    const names = [
        ...named(text, /\bmongodb(?:\+srv)?:\/\/[^\s"'/]{1,300}\/([\w-]+)/g),
        ...named(text, /\bget(?:Sibling)?DB\(\s*\\*["'`]([\w-]+)/g),
        ...named(text, /\bmongo(?:dump|restore|import|export)\b[^;&|\n]{0,400}?\s(?:--db|-d)[ \t=]{1,9}["']?([\w-]+)/g),
        ...named(ran, shellName),
        ...(text === ran || ran.includes("mongosh") ? named(ran, /(?:^|["'`;\n])[ \t]{0,40}use[ \t]{1,40}(?!strict\b)([\w-]+)/g) : []),
    ];
    const other = names.find(name => !throwaway.test(name) && !serverDatabase.test(name));
    if (other) return notThrowaway(other);
    // Where the names come from the server's list, a throwaway name elsewhere (the address, an output path)
    // says nothing: the filter itself must ask for one.
    const listed = /\b(?:getDBNames|getDBs|getDatabaseNames|listDatabases)\b/.test(text);
    // A name from a variable: getSiblingDB(name), or a shell loop with the variable in the address.
    const loops = /\b(?:for|foreach|ForEach-Object|while|xargs)\b|%\s{0,9}\{/i.test(text);
    const inAddress = /\bmongodb(?:\+srv)?:\/\/[^\s"'/]{1,300}\/[${]|\s(?:--db|-d)[ \t=]{1,9}["']?[${]|\bmongosh(?:[ \t]{1,9}--quiet)?[ \t]{1,9}["']?[${]/.test(ran);
    const computed = /\bget(?:Sibling)?DB\(\s*(?![\s"'`\\)])/.test(text) || (listed && loops && inAddress);
    const excludes = /(?<!#)!\s{0,9}(?:\/|[\w.]{1,80}\.(?:startsWith|includes|match|test)\()|\bgrep\s{1,9}(?:-\w{1,9}\s{1,9}){0,5}-\w{0,9}v|\s-not(?:match|like)\b/i.test(text);
    const keeps = listed ? throwawayFilter.test(text) : throwaway.test(text);
    if (computed && (!keeps || /(?<!\w)_?restored/i.test(text) || excludes)) {
        return "this picks databases with a filter that can also match the developer's real data or a copy of it. Keep to throwaway names, for example `/^fintrack_(it|budget)_/`, and never by what a name is not.";
    }
    return null;
}

// A dump or restore works on every database unless it is given one. Comments, redirections and, for a dump or
// an export, the output path do not count as the name. Returns the reason to block, or null.
function dumpsOtherDatabases(text, ran) {
    for (const part of ran) {
        for (const match of part.matchAll(dumpTool)) {
            const args = part.slice(match.index + match[0].length, match.index + 4000);
            if (/^\s*--(?:version|help)\b/.test(args)) continue;
            let source = args.replace(/\s#.*/g, " ").replace(/>{1,2}\s{0,9}(?:"[^"]*"|'[^']*'|\S+)/g, " ");
            if (/dump|export/.test(match[1])) source = source.replace(/\s(?:--out|-o|--archive)[ \t=]{1,9}(?:"[^"]*"|'[^']*'|\S+)/g, " ");
            if (throwaway.test(source) || (source.includes("$") && throwaway.test(text))) continue;
            return "a dump, restore, import or export that names no throwaway database can reach every database, the developer's real data too. Name a `fintrack_e2e_*` database.";
        }
    }
    return null;
}

// The command without its git and gh parts, so that a message may name the database, and what runs before
// or after git is still checked. Commands inside a git argument ("$(...)") are kept. Text that cannot be
// split (an open quote) is returned whole: it is then checked as if nothing in it were git's.
function withoutGit(cmd, powerShell) {
    const { parts, closed } = splitCommands(cmd, 0, powerShell, false);
    return closed ? keepOthers(parts) : cmd;
}

function keepOthers(parts) {
    const git = /^\s*(?:(?:then|do|else|if|while|until|time|!)\s+|\w+=(?:"[^"]*"|'[^']*'|[^\s"']*)\s+)*(?:"(?:[^"]*[/\\])?(?:git|gh)(?:\.exe)?"|'(?:[^']*[/\\])?(?:git|gh)(?:\.exe)?'|"?\$\{?(?:git|gh)\}?"?|(?:[^\s"']*[/\\])?(?:git|gh)(?:\.exe)?)(?=\s|$)/i;
    return parts.map(part => git.test(part.text) ? part.nested.join("\n") + "\n" : part.text).join("");
}

// Splits at ; & | newlines and brackets outside quotes. Each part keeps its text (heredoc bodies and the
// separator after it included) and what its "$(...)" run. Only as much shell grammar as this guard needs.
function splitCommands(text, start, powerShell, nested) {
    const parts = [];
    let part, heredocs = [], depth = 0, braces = 0, i = start;
    const next = () => { part = { text: "", nested: [], heredoc: false }; parts.push(part); };
    const take = end => { part.text += text.slice(i, end); i = end; };
    const open = () => ({ parts, end: text.length, closed: false });
    next();
    while (i < text.length) {
        const c = text[i], before = i > start ? text[i - 1] : "\n";
        const hereString = powerShell && /^@(["'])[ \t]*\r?\n/.exec(text.slice(i, i + 80));
        if (hereString) {
            const end = text.indexOf(`\n${hereString[1]}@`, i + 2);
            if (end < 0) return open();
            take(end + 3);
        } else if (c === (powerShell ? "`" : "\\")) {
            take(i + 2);
        } else if (c === "'") {
            let end = i + 1;
            while (end < text.length && text[end] !== "'") end += before === "$" && !powerShell && text[end] === "\\" ? 2 : 1;
            if (end >= text.length) return open();
            take(end + 1);
        } else if (c === "\"") {
            take(i + 1);
            while (i < text.length && text[i] !== "\"") {
                if (text[i] === (powerShell ? "`" : "\\")) {
                    take(i + 2);
                } else if (text.startsWith("$(", i)) {
                    const inner = splitCommands(text, i + 2, powerShell, true);
                    if (!inner.closed) return open();
                    const commands = inner.parts.filter(p => p.text.trim());
                    // "$(cat <<'EOF' ...)" only passes text on: the usual form of a long commit message.
                    const message = commands.length === 1 && commands[0].heredoc && /^\s*cat\b/.test(commands[0].text);
                    if (!message) part.nested.push(keepOthers(inner.parts));
                    take(inner.end);
                } else {
                    take(i + 1);
                }
            }
            if (i >= text.length) return open();
            take(i + 1);
        } else if (c === "#" && /[\s;&|(]/.test(before)) {
            const end = text.indexOf("\n", i);
            take(end < 0 ? text.length : end);
        } else if (!powerShell && text.startsWith("<<<", i)) {
            take(i + 3);
        } else if (!powerShell && text.startsWith("<<", i)) {
            const heredoc = /^<<(-?)[ \t]*\\?(["']?)([\w.-]+)\2/.exec(text.slice(i, i + 200));
            if (heredoc) heredocs.push({ part, tabs: heredoc[1] !== "", word: heredoc[3] });
            take(i + (heredoc ? heredoc[0].length : 2));
        } else if (c === "\n") {
            take(i + 1);
            for (const heredoc of heredocs) {
                heredoc.part.heredoc = true;
                for (let done = false; !done;) {
                    if (i >= text.length) return open();
                    const lineEnd = text.indexOf("\n", i);
                    const end = lineEnd < 0 ? text.length : lineEnd;
                    const line = text.slice(i, end).replace(/\r$/, "");
                    done = (heredoc.tabs ? line.replace(/^\t+/, "") : line) === heredoc.word;
                    heredoc.part.text += text.slice(i, end + 1);
                    i = Math.min(end + 1, text.length);
                }
            }
            heredocs = [];
            next();
        } else if (nested && c === ")" && depth === 0) {
            return { parts, end: i + 1, closed: true };
        } else if (c === "{" && !/[\s;&|(]/.test(before)) {
            braces++; // stash@{0}, ${name}
            take(i + 1);
        } else if (c === "}" && braces > 0) {
            braces--;
            take(i + 1);
        } else if (/[;|(){}]/.test(c) || (c === "&" && before !== ">" && text[i + 1] !== ">")) {
            if (c === "(") depth++;
            if (c === ")") depth--;
            take(i + 1);
            next();
        } else {
            take(i + 1);
        }
    }
    return { parts, end: i, closed: !nested && heredocs.length === 0 };
}

function currentBranch(cwd) {
    try {
        return execFileSync("git", ["branch", "--show-current"], { cwd, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] }).trim();
    } catch {
        return "";
    }
}

function normal(p) {
    return String(p).replace(/\\/g, "/").replace(/^\/([a-z])\//i, "$1:/").replace(/\/+$/, "").toLowerCase();
}

function inside(dir, root) {
    const d = normal(dir), r = normal(root);
    return d === r || d.startsWith(r + "/");
}

function mentionsRepo(cmd) {
    const text = cmd.replace(/\\/g, "/").replace(/(^|[\s"'])\/([a-z])\//gi, "$1$2:/").toLowerCase();
    return text.includes(normal(repoRoot));
}
