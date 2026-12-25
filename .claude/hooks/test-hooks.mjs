// Self-test of the hooks: node .claude/hooks/test-hooks.mjs (from the repository root). Runs each hook as
// Claude Code does (JSON on stdin) and checks the exit code: 2 blocks, 0 lets the call through.

import { spawnSync } from "node:child_process";
import { mkdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..", "..");
let failures = 0, count = 0;

const guard = [
    // [command, cwd, expected exit code]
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
    ["git commit -F - <<'EOF'\nblock mongosh on fintrack_restored_2026-12-06_2130\nEOF", repoRoot, 0],
    ["git commit -F - <<'EOF'\nblock mongosh on the real fintrack database\nEOF", repoRoot, 0],
    ["\"/c/Program Files/GitHub CLI/gh.exe\" pr create --title t --body \"mongosh never touches fintrack\"", repoRoot, 0],
    ["dotnet test --project tests/FinTrack.Budget.Infrastructure.IntegrationTests", repoRoot, 0],
];
for (const [command, cwd, expected] of guard) {
    expect(`bash-guard: ${command.split("\n")[0]}`, run("bash-guard.mjs", { tool_name: "Bash", tool_input: { command }, cwd }), expected);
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
    for (const [name, content, expected] of [["real.js", "db.getSiblingDB('fintrack').buckets.find()\n", 2], ["e2e.js", "db.getSiblingDB('fintrack_e2e_2_step17').dropDatabase()\n", 0]]) {
        const path = join(dir, name);
        writeFileSync(path, content);
        const command = `mongosh "mongodb://localhost:27017/?replicaSet=rs0" --file ${path.replace(/\\/g, "/")}`;
        expect(`bash-guard: mongosh --file ${name}`, run("bash-guard.mjs", { tool_name: "Bash", tool_input: { command }, cwd: repoRoot }), expected);
    }
} finally {
    rmSync(dir, { recursive: true, force: true });
}

console.log(`${count - failures} of ${count} hook checks passed.`);
process.exit(failures ? 1 : 0);

function run(script, input) {
    return spawnSync(process.execPath, [join(here, script)], { input: JSON.stringify(input), encoding: "utf8" });
}

function expect(name, result, expected) {
    count++;
    if (result.status === expected) return;
    failures++;
    console.log(`FAIL ${name}: exit ${result.status}, expected ${expected}. ${result.stderr.trim()}`);
}
