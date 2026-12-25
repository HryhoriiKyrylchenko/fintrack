// PreToolUse hook for Bash and PowerShell (.claude/settings.json): blocks commands that are known to be wrong
// in this repository. Exit code 2 blocks the call, and Claude reads the reason from stderr.
// Rules are deliberately narrow: a false block costs a turn, a missed one costs what the rule protects.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(join(dirname(fileURLToPath(import.meta.url)), "..", ".."));

// The local database `fintrack` holds the developer's real data. Throwaway databases have a suffix
// (fintrack_e2e_*, fintrack_it_*, fintrack_budget_*), so the bare lower-case word is the real one;
// paths and namespaces are spelled `FinTrack`. A copy restored by backup-local.ps1 holds the same data:
// fintrack_restored_<yyyy-MM-dd_HHmm>. A restored throwaway (fintrack_e2e_*_restored_*) stays allowed.
const realDatabase = /(?<![\w-])fintrack(_restored[\w-]*)?(?![\w-])/;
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
    const database = checkDatabase(cmd, cwd);
    if (database) return database;
    // As an MSBuild property (-p:, /p:, --property:) or an environment variable set at the start of a
    // command; the bare words in a commit message or an echo are fine.
    if (/([-/]p:|--?property:)NuGetAudit\s*=\s*false|\$env:NuGetAudit\s*=|(^|[;&|]\s*|\bexport\s+)NuGetAudit=false(\s|$)/im.test(cmd)) {
        return "never switch off NuGet audit. A new advisory is fixed on its own branch first; stop and tell the developer.";
    }
    if (/\bdotnet\s+(build|test|restore|publish|run|pack)\b[^|;&\n]*\s-q(\s|$)/.test(cmd)) {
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
    // git and gh never reach MongoDB, and their messages may name the tools and the database in prose.
    if (/^\s*(cd\s+("[^"]*"|\S+)\s*&&\s*)?("[^"]*gh(\.exe)?"|\S*\bgh(\.exe)?|git)\s/.test(cmd)) return null;
    const realData = "the database `fintrack` and its restored copies (`fintrack_restored_*`) hold the developer's real data; Claude never reads, writes or drops them. Use a throwaway `fintrack_e2e_*` database (skill e2e-run); anything on the real data the developer runs themselves.";
    if (/(^|[\s;&|(/\\])(mongosh|mongo|mongodump|mongorestore|mongoimport|mongoexport)(\.exe)?(\s|$)/.test(cmd)) {
        if (realDatabase.test(cmd)) return realData;
        for (const script of cmd.match(/[^\s'"]+\.js\b/g) ?? []) {
            try {
                if (realDatabase.test(readFileSync(resolve(cwd, script), "utf8"))) return `${realData} (in ${script})`;
            } catch { /* not a readable file: nothing to check */ }
        }
    }
    const startsApi = /\brun-local\.ps1\b/.test(cmd) || /\bfunc(\.exe)?\s+(host\s+)?start\b/.test(cmd)
        || (/\bdotnet\s+run\b/.test(cmd) && (/FinTrack\.Api\b/.test(cmd) || inside(cwd, join(repoRoot, "src", "Api"))));
    if (startsApi && !throwawayDatabase.test(cmd)) {
        return "starting the Api without a throwaway database would open the real `fintrack` (local.settings.json). Set `$env:Mongo__DatabaseName = 'fintrack_e2e_<phase>_step<NN>'` in the same command (skill e2e-run).";
    }
    if (/\bFinTrack\.Tools\b/.test(cmd) && realDatabase.test(cmd)) return realData;
    if (/\bbackup-local\.ps1\b/.test(cmd) && /-TargetDatabase(\s+|:\s*)['"]?fintrack(_restored[\w-]*)?(?![\w-])/i.test(cmd)) {
        return "restoring into `fintrack` or a restored copy of it (`fintrack_restored_*`) replaces the developer's real data; only the developer does that.";
    }
    return null;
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
