// PreToolUse hook for Bash and PowerShell (.claude/settings.json): blocks commands that are known to be wrong
// in this repository. Exit code 2 blocks the call, and Claude reads the reason from stderr.
// Rules are deliberately narrow: a false block costs a turn, a missed one costs what the rule protects.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = resolve(join(dirname(fileURLToPath(import.meta.url)), "..", ".."));

let input = {};
try { input = JSON.parse(readFileSync(0, "utf8")); } catch { process.exit(0); }
const command = String(input.tool_input?.command ?? "");
const reason = check(command, input.cwd ?? process.cwd(), currentBranch);
if (reason) {
    process.stderr.write(`Blocked by .claude/hooks/bash-guard.mjs: ${reason}\n`);
    process.exit(2);
}

// Returns the reason to block, or null. Exported shape kept simple so test-hooks.mjs can run it as a process.
function check(cmd, cwd, branchOf) {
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
