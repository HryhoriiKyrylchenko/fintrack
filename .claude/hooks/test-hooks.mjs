// Self-test of the hooks: node .claude/hooks/test-hooks.mjs (from the repository root). Runs each hook as
// Claude Code does (JSON on stdin) and checks the exit code: 2 blocks, 0 lets the call through.

import { spawn, spawnSync } from "node:child_process";
import { mkdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { availableParallelism } from "node:os";
import { fileURLToPath } from "node:url";
import { sectionNames } from "./test-gate.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..", "..");
let failures = 0, count = 0;

const guard = [
    // [command, cwd, expected exit code, tool (Bash when left out)]
    ["dotnet build -c Release -p:NuGetAudit=false", repoRoot, 2],
    ["dotnet restore /p:NuGetAudit=false", repoRoot, 2],
    ["dotnet build --property:NuGetAudit=false", repoRoot, 2],
    ["NuGetAudit=false dotnet restore", repoRoot, 2],
    ["export NuGetAudit=false && dotnet build", repoRoot, 2],
    ["$env:NuGetAudit = 'false'; dotnet build", repoRoot, 2],
    ["git commit -F - <<'EOF'\nguard for known-wrong commands (NuGetAudit=false, dotnet -q)\nEOF", repoRoot, 0],
    ["grep -rn NuGetAudit Directory.Build.props", repoRoot, 0],
    ["dotnet build -q", repoRoot, 2],
    ["dotnet test --project tests/X -q", repoRoot, 2],
    ["dotnet build -v q", repoRoot, 0],
    ["dotnet test --project tests/FinTrack.Shared.Tests -c Release", repoRoot, 0],
    ["cat src/Api/FinTrack.Api/local.settings.json", repoRoot, 2],
    ["Get-Content src/Api/FinTrack.Api/local.settings.json", repoRoot, 2],
    ["cat src/Api/FinTrack.Api/local.settings.example.json", repoRoot, 0],
    ["git status -- local.settings.json", repoRoot, 0],
    ["python -c \"print(1)\"", repoRoot, 2],
    ["python - < x.py", repoRoot, 2],
    ["python3 <<EOF\nprint(1)\nEOF", repoRoot, 2],
    ["python -I C:/tmp/script.py", repoRoot, 0],
    ["dotnet --list-sdks", "C:/Windows", 2],
    [`cd "${repoRoot.replace(/\\/g, "/")}" && dotnet build`, "C:/Windows", 0],
    ["cd tests/FinTrack.Budget.Domain.Tests && dotnet stryker --project X.csproj", repoRoot, 0],
    ["git push --force", repoRoot, 2],
    ["git push -f origin stage-2/x", repoRoot, 2],
    ["git push --force-with-lease origin stage-2/x", repoRoot, 2],
    ["git push origin +stage-2/x", repoRoot, 2],
    ["git push origin main", repoRoot, 2],
    ["git push origin HEAD:main", repoRoot, 2],
    ["git push -u origin stage-2/17-accounts-switch", repoRoot, 0],
    ["git log --oneline -5 && git status", repoRoot, 0],
    // The real database `fintrack`
    ["mongosh \"mongodb://localhost:27017/fintrack?replicaSet=rs0\" --quiet --eval \"db.buckets.find()\"", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/?replicaSet=rs0\" --eval \"db.getSiblingDB('fintrack').dropDatabase()\"", repoRoot, 2],
    ["mongosh --quiet --eval \"use fintrack\"", repoRoot, 2],
    ["mongosh --eval 'db.adminCommand({listDatabases:1}).databases.filter(d => /^fintrack/.test(d.name)).forEach(d => db.getSiblingDB(d.name).dropDatabase())'", repoRoot, 2],
    ["mongodump --db fintrack --out C:/dump", repoRoot, 2],
    ["mongorestore --nsInclude 'fintrack.*' C:/dump", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_2_step17?replicaSet=rs0\" --quiet --eval \"db.dropDatabase()\"", repoRoot, 0],
    ["mongosh \"mongodb://localhost:27017/?replicaSet=rs0\" --quiet --eval 'db.adminCommand({listDatabases:1,nameOnly:true}).databases.map(d => d.name).filter(n => /^fintrack_it_\\d{8}_\\d{6}_[0-9a-f]{16}$/.test(n) || /^fintrack_budget_\\d{8}_\\d{6}_[0-9a-f]{12}$/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 0],
    ["mongosh --quiet --eval \"db.adminCommand({listDatabases:1,nameOnly:true})\"", repoRoot, 0],
    ["pwsh scripts/run-local.ps1 *> C:/tmp/run-local.log", repoRoot, 2],
    ["$env:Mongo__DatabaseName = 'fintrack'; pwsh scripts/run-local.ps1", repoRoot, 2],
    ["$env:Mongo__DatabaseName = 'fintrack_e2e_2_step17'\n$env:FxRates__Timeout = '00:00:02'\npwsh scripts/run-local.ps1 *> C:/tmp/run-local.log", repoRoot, 0],
    ["Mongo__DatabaseName=fintrack_e2e_x pwsh scripts/run-local.ps1", repoRoot, 0],
    ["func start", join(repoRoot, "src", "Api", "FinTrack.Api"), 2],
    ["dotnet run", join(repoRoot, "src", "Api", "FinTrack.Api"), 2],
    ["dotnet run --project src/Api/FinTrack.Api", repoRoot, 2],
    ["dotnet run --project src/Web/FinTrack.Web", repoRoot, 0],
    ["dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database fintrack", repoRoot, 2],
    ["dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database fintrack_e2e_2_step18", repoRoot, 0],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase fintrack", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200", repoRoot, 0],
    ["pwsh scripts/backup-local.ps1 -Destination C:/b -Database fintrack", repoRoot, 0],
    // Restored copies of it (backup-local.ps1: fintrack_restored_<backup time>, with hyphens in the date)
    ["mongosh \"mongodb://localhost:27017/fintrack_restored_2026-12-06_2130?replicaSet=rs0\" --quiet --eval \"db.dropDatabase()\"", repoRoot, 2],
    ["mongosh --quiet --eval \"db.getSiblingDB('fintrack_restored_2026-12-06_2130').buckets.find()\"", repoRoot, 2],
    ["mongosh --eval 'db.adminCommand({listDatabases:1}).databases.filter(d => /^fintrack_restored_/.test(d.name)).forEach(d => db.getSiblingDB(d.name).dropDatabase())'", repoRoot, 2],
    ["mongodump --db fintrack_restored_2026-12-06_2130 --out C:/dump", repoRoot, 2],
    ["mongorestore --nsInclude 'fintrack_restored_2026-12-06_2130.*' C:/dump", repoRoot, 2],
    ["$env:Mongo__DatabaseName = 'fintrack_restored_2026-12-06_2130'; pwsh scripts/run-local.ps1", repoRoot, 2],
    ["dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database fintrack_restored_2026-12-06_2130", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase fintrack_restored_2026-12-06_2130", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase fintrack; echo done", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase:fintrack_restored_2026-12-06_2130", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase fintrack_e2e_2_step02_restored", repoRoot, 0],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_2_step02_restored?replicaSet=rs0\" --quiet --eval \"db.dropDatabase()\"", repoRoot, 0],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_2_step02_restored_2026-12-06_2130?replicaSet=rs0\" --quiet --eval \"db.dropDatabase()\"", repoRoot, 0],
    // The weekly restore test runs, and the tools it drives stay blocked on the real database
    ["pwsh scripts/dev/test-backup.ps1", repoRoot, 0],
    ["pwsh scripts/dev/test-backup.ps1 -ChangeRestored Index", repoRoot, 0],
    ["pwsh scripts/dev/test-backup.ps1; mongodump --db fintrack --out C:/dump", repoRoot, 2],
    ["pwsh scripts/dev/test-backup.ps1; mongorestore --nsInclude 'fintrack.*' C:/dump", repoRoot, 2],
    ["pwsh scripts/dev/test-backup.ps1; mongosh mongodb://localhost:27017/fintrack --eval 'db.dropDatabase()'", repoRoot, 2],
    // git and gh are left out of the database checks, the rest of the command is not
    ["git status; mongosh mongodb://localhost:27017/fintrack --eval 'db.dropDatabase()'", repoRoot, 2],
    ["git status && mongodump --db fintrack --out C:/dump", repoRoot, 2],
    ["git status\nmongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["git log --oneline | mongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["git log 2>&1 & mongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["(git status; mongosh mongodb://localhost:27017/fintrack)", repoRoot, 2],
    ["if git status; then mongosh mongodb://localhost:27017/fintrack; fi", repoRoot, 2],
    ["git log -1 $(mongosh mongodb://localhost:27017/fintrack)", repoRoot, 2],
    ["git commit -m \"count: $(mongosh mongodb://localhost:27017/fintrack --eval 'db.x.count()')\"", repoRoot, 2],
    ["git commit -m \"$(cat <<'EOF' | mongosh mongodb://localhost:27017/fintrack\nx\nEOF\n)\"", repoRoot, 2],
    ["git commit -F - <<'EOF' && mongosh mongodb://localhost:27017/fintrack\nmessage\nEOF", repoRoot, 2],
    ["git commit -F - <<'EOF'\nmessage\nEOF\nmongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["git status # don't\nmongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["git commit -m 'unclosed; mongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["\"/c/Program Files/GitHub CLI/gh.exe\" pr list; mongosh mongodb://localhost:27017/fintrack", repoRoot, 2],
    ["git switch main && pwsh scripts/run-local.ps1", repoRoot, 2],
    ["git commit -m @'\nit's done\n'@; mongosh mongodb://localhost:27017/fintrack", repoRoot, 2, "PowerShell"],
    ["git status; & 'C:/Programs/mongosh/mongosh.exe' mongodb://localhost:27017/fintrack", repoRoot, 2, "PowerShell"],
    ["git add C:\\x\\; mongosh mongodb://localhost:27017/fintrack", repoRoot, 2, "PowerShell"],
    ["git commit -m \"stop; mongosh on fintrack (and `\"fintrack_restored`\")\"", repoRoot, 0, "PowerShell"],
    ["git commit -m @'\nit's \"done\"; mongosh fintrack\n'@", repoRoot, 0, "PowerShell"],
    ["git commit -m \"block it; mongosh fintrack && run-local.ps1 (func start)\"", repoRoot, 0],
    ["git commit -m 'block it; mongosh fintrack'", repoRoot, 0],
    ["git commit -m \"$(cat <<'EOF'\nblock it; don't run mongosh on fintrack (ever)\nEOF\n)\"", repoRoot, 0],
    ["git add -A && git commit -q -F - <<'EOF' && git log -1\ndon't run mongosh; on fintrack\nEOF", repoRoot, 0],
    ["git commit -F - 2>&1 <<'EOF'\nmongosh fintrack\nEOF", repoRoot, 0],
    ["git stash push -m \"mongosh fintrack\" && git stash drop stash@{0}", repoRoot, 0],
    ["GH=\"/c/Program Files/GitHub CLI/gh.exe\"\n\"$GH\" pr create --body-file - <<'E'\nmongosh fintrack\nE", repoRoot, 0],
    ["cd C:/tmp && git commit -m \"mongosh fintrack\"", repoRoot, 0],
    ["mongosh mongodb://localhost:27017/fintrack_e2e_x --eval 'db.stats()'; git commit -m 'the real fintrack'", repoRoot, 0],
    // Names and filters that reach real data without naming it: only known throwaway prefixes pass
    ["mongosh --eval 'db.adminCommand({listDatabases:1}).databases.map(d => d.name).filter(n => n.startsWith(\"fintrack_\")).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => /^fintrack_(it|restored)_/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => /_restored_/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => /^fintrack_it_/.test(n) || /_restored_/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => !n.startsWith(\"fintrack_e2e_\")).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => n.startsWith(\"fintrack_e2e_\")).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 0],
    ["mongosh --eval 'db.getMongo().getDBNames().filter(n => /^fintrack_(it|budget)_/.test(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 0],
    // ... also when the address names a throwaway database
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_x\" --eval 'db.getMongo().getDBNames().forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_x\" --eval 'db.getMongo().getDBNames().filter(n => n !== \"admin\").forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_x\" --eval 'db.getMongo().getDBNames().filter(n => ![\"admin\",\"local\",\"config\"].includes(n)).forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh fintrack_e2e_x --eval 'db.getMongo().getDBNames().filter(n => n !== \"fintrack_e2e_x\").forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/fintrack_e2e_x\" --eval 'db.getMongo().getDBNames().filter(n => n.startsWith(\"fintrack_it_\") && n !== \"admin\").forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 0],
    ["mongosh --eval '[\"fintrack_it_1\", \"fintrack_it_2\"].forEach(n => db.getSiblingDB(n).dropDatabase())'", repoRoot, 0],
    ["mongodump", repoRoot, 2],
    ["cd C:/tmp && mongodump; ls dump", repoRoot, 2],
    ["mongodump --out C:/tmp/fintrack_e2e_dump", repoRoot, 2],
    ["mongodump --gzip --archive=C:/tmp/fintrack_e2e_x.gz", repoRoot, 2],
    ["mongodump \\\n  --db fintrack_e2e_x \\\n  --out C:/dump", repoRoot, 0],
    ["DB=fintrack_e2e_x; mongodump --db $DB --out C:/dump", repoRoot, 0],
    ["mongodump --uri \"mongodb://localhost:27017/fintrack_e2e_x?replicaSet=rs0\" --out C:/dump", repoRoot, 0],
    ["mongorestore C:/dump/fintrack_e2e_x", repoRoot, 0],
    ["& \"C:/Program Files/MongoDB/Tools/100/bin/mongodump.exe\" --out C:/dump", repoRoot, 2, "PowerShell"],
    ["grep -rn mongodump docs", repoRoot, 0],
    ["command -v mongosh mongodump mongorestore", repoRoot, 0],
    ["Get-Command mongodump -ErrorAction SilentlyContinue", repoRoot, 0, "PowerShell"],
    ["mongosh --quiet mycopy --eval 'db.dropDatabase()'", repoRoot, 2],
    ["mongosh localhost:27017/mycopy --eval 'db.dropDatabase()'", repoRoot, 2],
    ["timeout 20 mongosh --quiet mycopy --eval 'db.stats()'", repoRoot, 2],
    ["mongosh --quiet fintrack_e2e_x --eval 'db.dropDatabase()'", repoRoot, 0],
    ["mongosh --quiet --host localhost --eval 'db.version()'", repoRoot, 0],
    ["grep -rn \"use mongosh\" docs", repoRoot, 0],
    ["git log | % {mongosh mongodb://localhost:27017/fintrack}", repoRoot, 2, "PowerShell"],
    // However the tool is started ...
    ["$r = mongodump --out C:/d", repoRoot, 2, "PowerShell"],
    ["$r = mongosh --quiet mycopy --eval 'db.dropDatabase()'", repoRoot, 2, "PowerShell"],
    ["& \"mongodump\" --out C:/d", repoRoot, 2, "PowerShell"],
    ["if mongodump --out C:/d; then echo ok; fi", repoRoot, 2],
    ["! mongodump --out C:/d", repoRoot, 2],
    ["timeout -k 5 60 mongodump --out C:/d", repoRoot, 2],
    ["docker exec mongo mongodump --out /dump", repoRoot, 2],
    ["bash -c \"mongodump --out C:/d\"", repoRoot, 2],
    ["bash -c \"mongosh mycopy --eval 'db.dropDatabase()'\"", repoRoot, 2],
    ["echo \"$(mongosh mycopy --eval 'db.stats()')\"", repoRoot, 2],
    ["mongosh --port 27017 mycopy --eval 'db.stats()'", repoRoot, 2],
    ["mongodump --archive > C:/tmp/fintrack_e2e_x.archive", repoRoot, 2],
    ["mongodump --out C:/d # not fintrack_e2e_x", repoRoot, 2],
    ["mongodump --uri \"mongodb://localhost:27017/?replicaSet=rs0&directConnection=true\" --db fintrack_e2e_x --out C:/d", repoRoot, 0],
    // ... but not when it is only looked up
    ["grep -rnE \"mongosh|mongodump\" docs", repoRoot, 0],
    ["$t = Get-Command mongodump -ErrorAction SilentlyContinue", repoRoot, 0, "PowerShell"],
    ["echo \"mongosh is installed; mongodump too\"", repoRoot, 0],
    // The same loop in the shell
    ["for d in $(mongosh --quiet --eval 'db.getMongo().getDBNames().join(\" \")'); do mongosh \"mongodb://localhost:27017/$d\" --eval 'db.dropDatabase()'; done", repoRoot, 2],
    ["mongosh --quiet --eval 'db.getMongo().getDBNames().join(\"\\n\")' | grep -v '^fintrack_e2e_' | while read d; do mongosh \"mongodb://localhost:27017/$d\" --eval 'db.dropDatabase()'; done", repoRoot, 2],
    ["mongosh --quiet --eval 'db.getMongo().getDBNames().join(\"\\n\")' | grep '^fintrack_e2e_' | while read d; do mongosh \"mongodb://localhost:27017/$d\" --eval 'db.dropDatabase()'; done", repoRoot, 0],
    ["mongosh --eval 'db.adminCommand({listDatabases:1,filter:{name:{$regex:\"^fintrack_e2e_\"}}}).databases.forEach(d => db.getSiblingDB(d.name).dropDatabase())'", repoRoot, 0],
    // The splitter's own rules
    ["git status # don't\nmongosh mongodb://localhost:27017/fintrack\necho x # it's", repoRoot, 2],
    ["git log $'a\\'b'; mongosh mongodb://localhost:27017/fintrack # it's", repoRoot, 2],
    ["git commit -F - <<-EOF\n\tmongosh fintrack\n\tEOF", repoRoot, 0],
    ["git commit -F - <<'EOF'\r\nmongosh fintrack\r\nEOF\r\n", repoRoot, 0],
    ["git commit -m \"$(cat<<'EOF'\nmongosh fintrack\nEOF\n)\"", repoRoot, 0],
    ["ls -d tests/*/ && mongosh mongodb://localhost:27017/fintrack_e2e_x --eval 'db.stats()'", repoRoot, 0],
    ["mongodump --out C:/fintrack_e2e_x -d mycopy", repoRoot, 2],
    ["mongosh mongodb://localhost:27017/fintrack_copy --eval 'db.stats()'", repoRoot, 2],
    ["mongosh \"mongodb://localhost:27017/mycopy?replicaSet=rs0\" --eval 'db.stats()'", repoRoot, 2],
    ["mongosh mycopy --eval 'db.stats()'", repoRoot, 2],
    ["mongosh --eval \"db.getSiblingDB('mycopy').stats()\"", repoRoot, 2],
    ["mongosh --eval \"use mycopy\"", repoRoot, 2],
    ["mongodump --db=mycopy --out C:/dump", repoRoot, 2],
    ["mongodump --out C:/dump", repoRoot, 2],
    ["mongorestore C:/dump", repoRoot, 2],
    ["mongodump --version", repoRoot, 0],
    ["mongodump --db fintrack_e2e_x --out C:/dump", repoRoot, 0],
    ["mongosh \"mongodb://localhost:27017/admin\" --eval \"db.getSiblingDB('admin').runCommand({ping:1})\"", repoRoot, 0],
    ["mongosh \"mongodb://127.0.0.1:27017/?directConnection=true\" --eval \"rs.status()\"", repoRoot, 0],
    ["grep -rn mongosh docs", repoRoot, 0],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -TargetDatabase mycopy", repoRoot, 2],
    ["pwsh scripts/backup-local.ps1 -Restore C:/b/2026-12-20_1200 -Target fintrack", repoRoot, 2],
    ["dotnet run --project src/Tools/FinTrack.Tools.Migrate -- accounts-from-budget --database mycopy", repoRoot, 2],
    ...["e2e", "it", "budget", "accounts", "api", "tools"].map(p => [`mongosh mongodb://localhost:27017/fintrack_${p}_1 --eval 'db.dropDatabase()'`, repoRoot, 0]),
    ["git commit -F - <<'EOF'\nblock mongosh on fintrack_restored_2026-12-06_2130\nEOF", repoRoot, 0],
    ["git commit -F - <<'EOF'\nblock mongosh on the real fintrack database\nEOF", repoRoot, 0],
    ["\"/c/Program Files/GitHub CLI/gh.exe\" pr create --title t --body \"mongosh never touches fintrack\"", repoRoot, 0],
    ["dotnet test --project tests/FinTrack.Budget.Infrastructure.IntegrationTests", repoRoot, 0],
];
// Each check, and each section of test-gate.mjs, is its own process, so several run at a time.
const waiting = [
    ...sectionNames.map(name => () => gateSection(name)),
    ...guard.map(([command, cwd, expected, tool = "Bash"]) => async () =>
        expect(`bash-guard: ${command.split("\n")[0]}`, await runAsync("bash-guard.mjs", { tool_name: tool, tool_input: { command }, cwd }), expected)),
];
await Promise.all(Array.from({ length: Math.max(2, Math.min(10, availableParallelism() - 1)) }, async () => {
    for (let next; (next = waiting.shift());) await next();
}));

// A hook that runs into its time-out (10 s, .claude/settings.json) lets the command through, so very long
// commands must still be answered quickly.
const long = {
    "quoted text": `git commit -m "${"a b; ".repeat(60000)}"`,
    "a path": `mongosh ${"a/".repeat(150000)}`,
    "spaces": `git x; mongosh${" ".repeat(200000)}!`,
    "newlines": `mongosh x\n${"\n".repeat(200000)}!`,
    "negations": `mongosh --eval 'getDB(x) fintrack_it_ ${"!a.".repeat(60000)}'`,
    "addresses": `mongosh ${"mongodb://a".repeat(20000)}`,
    "dotnet": "dotnet build ".repeat(20000),
    "dumps": "mongodump --db ".repeat(20000),
    "nesting": `git commit -m "${"$(echo \"".repeat(2000)}`,
};
for (const script of ["bash-guard.mjs", "gate.mjs"]) for (const [name, command] of Object.entries(long)) {
    const start = Date.now();
    const { status } = run(script, { tool_name: "Bash", tool_input: { command }, cwd: repoRoot });
    const seconds = (Date.now() - start) / 1000;
    count++;
    if (seconds > 5 || (status !== 0 && status !== 2)) {
        failures++;
        console.log(`FAIL ${script}: a long command (${name}) took ${seconds} s, exit ${status}.`);
    }
}

const dir = join(repoRoot, ".claude", "metrics", "hook-test");
mkdirSync(dir, { recursive: true });
const files = [
    ["lf.cs", "class A\n{\n}\n", 0],
    ["crlf.cs", "class A\r\n{\r\n}\r\n", 2],
    ["bom.md", "\uFEFF# Title\n", 2],
    ["zwsp.md", "a\u200Bb\n", 2],
    ["crlf.cmd", "@echo off\r\n", 0],
    ["text.md", "Non-ASCII is fine: − → zł €\n", 0],
];
try {
    for (const [name, content, expected] of files) {
        const path = join(dir, name);
        writeFileSync(path, content);
        expect(`edit-check: ${name}`, run("edit-check.mjs", { tool_name: "Write", tool_input: { file_path: path } }), expected);
    }
    for (const [name, content, expected] of [["real.js", "db.getSiblingDB('fintrack').buckets.find()\n", 2], ["real.mjs", "db.getSiblingDB('fintrack').buckets.find()\n", 2], ["copy.js", "db.getSiblingDB('mycopy').buckets.find()\n", 2],
        ["strict.js", "'use strict';\ndb.getSiblingDB('fintrack_e2e_x').stats();\n", 0], ["shebang.js", "#!/usr/bin/env mongosh\nconst name = 'fintrack_e2e_x';\ndb.getSiblingDB(name).stats();\n", 0],
        ["e2e.js", "db.getSiblingDB('fintrack_e2e_2_step17').dropDatabase()\n", 0]]) {
        const path = join(dir, name);
        writeFileSync(path, content);
        const command = `mongosh "mongodb://localhost:27017/?replicaSet=rs0" --file .claude/metrics/hook-test/${name}`;
        expect(`bash-guard: mongosh --file ${name}`, run("bash-guard.mjs", { tool_name: "Bash", tool_input: { command }, cwd: repoRoot }), expected);
    }
} finally {
    rmSync(dir, { recursive: true, force: true });
}

console.log(`${count - failures} of ${count} hook checks passed.`);
process.exit(failures ? 1 : 0);

function run(script, input) {
    return spawnSync(process.execPath, [join(here, script)], { input: JSON.stringify(input), encoding: "utf8", timeout: 10000 });
}

async function gateSection(section) {
    const { status, stdout, stderr } = await runAsync("test-gate.mjs", null, [section], 300000);
    const results = stdout.split("\n").filter(Boolean).map(line => JSON.parse(line));
    expect(`${section}: the section ran to its end`, { status, stderr }, results.length ? 0 : -1);
    for (const [name, passed, detail] of results) {
        count++;
        if (passed) continue;
        failures++;
        console.log(`FAIL ${name}: ${detail}`);
    }
}

function runAsync(script, input, args = [], timeout = 10000) {
    return new Promise(done => {
        const child = spawn(process.execPath, [join(here, script), ...args], { stdio: ["pipe", "pipe", "pipe"], timeout });
        let stderr = "", stdout = "";
        child.stdout.on("data", data => { stdout += data; });
        child.stderr.on("data", data => { stderr += data; });
        child.on("close", status => done({ status, stdout, stderr }));
        child.stdin.end(JSON.stringify(input));
    });
}

function expect(name, result, expected) {
    count++;
    if (result.status === expected) return;
    failures++;
    console.log(`FAIL ${name}: exit ${result.status}, expected ${expected}. ${result.stderr.trim()}`);
}
