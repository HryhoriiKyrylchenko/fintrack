// Self-test of scripts/dev/sonar-check.ps1: a section of test-gate.mjs, which gives it a throwaway repository.
// A script stands in for dotnet: it "builds" by writing the findings files that the case prepared (SARIF, one per
// project), or by failing with compiler lines. An empty file stands in for the analyzer. The check's output folder
// lies under the temp folder, which is moved into the repository's ignored folder: the real one is never touched.

import { execFileSync, spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { delimiter, dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const source = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "scripts", "dev", "sonar-check.ps1");

const stub = `
$artifacts = $args[[Array]::IndexOf($args, '--artifacts-path') + 1]
Add-Content (Join-Path $PSScriptRoot 'artifacts.txt') $artifacts
$failure = Join-Path $PSScriptRoot 'build-errors.txt'
if (Test-Path $failure) { Get-Content $failure; exit 1 }
foreach ($project in 'P', 'Q') {
    $folder = Join-Path $artifacts "obj/$project/debug"
    New-Item -ItemType Directory -Force $folder | Out-Null
    Copy-Item (Join-Path $PSScriptRoot "$project.sarif") (Join-Path $folder 'sonar.sarif')
}
exit 0
`;

export function sonarCheck(repo, check) {
    copyFileSync(source, join(repo, "scripts/dev/sonar-check.ps1"));
    for (const project of ["P", "Q"]) write(repo, `src/${project}/${project}.csproj`, "<Project />\n");
    write(repo, "src/b.cs", "class B;\n");
    execFileSync("git", ["add", "-A"], { cwd: repo });
    execFileSync("git", ["commit", "-q", "-m", "projects"], { cwd: repo });
    execFileSync("git", ["branch", "-f", "main", "HEAD"], { cwd: repo });
    write(repo, "src/a.cs", "class A { int x; }\n");

    const stubs = join(repo, ".claude/metrics/stubs"), temp = join(repo, ".claude/metrics/temp"), cache = join(repo, ".claude/metrics/nuget");
    mkdirSync(temp, { recursive: true });
    write(repo, ".claude/metrics/stubs/dotnet.ps1", stub);
    const version = /\$analyzerVersion = '([^']+)'/.exec(readFileSync(source, "utf8"))[1];
    write(repo, `.claude/metrics/nuget/sonaranalyzer.csharp/${version}/analyzers/SonarAnalyzer.CSharp.dll`, "");
    const path = Object.keys(process.env).find(name => name.toUpperCase() === "PATH") ?? "PATH";
    const env = { ...process.env, [path]: stubs + delimiter + process.env[path], TEMP: temp, TMP: temp, TMPDIR: temp, NUGET_PACKAGES: cache };

    // One finding of the compiler or an analyzer. A file of null has no location, a level of null is left out.
    const result = (ruleId, level, file, line, text, more = {}) => ({
        ruleId, ...(level ? { level } : {}), message: { text }, ...more,
        ...(file ? { locations: [{ physicalLocation: { artifactLocation: { uri: pathToFileURL(join(repo, file)).href }, region: { startLine: line } } }] } : {}),
    });
    const sarif = results => JSON.stringify({ version: "2.1.0", runs: [{ results, tool: { driver: { rules: [{ id: "S1000" }, { id: "S2000" }] } } }] });
    const expect = (name, { p = [], q = [], errors = null, args = [], status, shown = [], hidden = [] }) => {
        write(repo, ".claude/metrics/stubs/P.sarif", sarif(p));
        write(repo, ".claude/metrics/stubs/Q.sarif", sarif(q));
        const failure = join(stubs, "build-errors.txt");
        rmSync(failure, { force: true });
        if (errors) writeFileSync(failure, errors.join("\n") + "\n");
        const run = spawnSync("pwsh", ["-NoProfile", "-File", join(repo, "scripts/dev/sonar-check.ps1"), "-Base", "main", ...args], { cwd: repo, encoding: "utf8", env, timeout: 90000 });
        const output = `${run.stdout}${run.stderr}`, lines = output.split(/\r?\n/);
        // A whole line each: a wrapped or shortened one would not name the place.
        const passed = run.status === status && shown.every(text => lines.includes(text)) && !hidden.some(text => output.includes(text));
        check(`sonar-check.ps1: ${name}`, passed, `exit ${run.status}, expected ${status}. ${run.error?.message ?? ""} ${output.slice(-2000)}`);
    };

    const unused = "The variable 'x' is declared but never used";
    const warning = result("CS0168", "warning", "src/b.cs", 4, unused);
    const line = `src/b.cs:4: CS0168 ${unused}`;
    const finding = result("S1000", "warning", "src/a.cs", 1, "a finding of Sonar");

    expect("no findings: notes and suppressed warnings do not count", {
        p: [result("IDE0058", "note", "src/a.cs", 1, "a note"), result("CA1000", "none", "src/a.cs", 1, "nothing"),
            result("CS0168", "warning", "src/a.cs", 1, "switched off", { suppressions: [{ kind: "inSource" }] }),
            result("S1000", "warning", "src/a.cs", 1, "kept on purpose", { suppressions: [{ kind: "inSource" }] })],
        status: 0, shown: ["sonar-check: 0 findings in 1 changed files."], hidden: ["a note", "switched off", "kept on purpose"],
    });
    check("sonar-check.ps1: its output folder is the one of the test", existsSync(join(stubs, "artifacts.txt"))
        && resolve(readFileSync(join(stubs, "artifacts.txt"), "utf8").trim()).toLowerCase().startsWith(resolve(temp).toLowerCase()), "it is elsewhere");
    expect("a Sonar finding alone gives 1", { p: [finding], status: 1, shown: ["src/a.cs:1: S1000 a finding of Sonar", "sonar-check: 1 findings in 1 changed files."] });
    expect("a compiler warning in a file that did not change gives 2 and shows its line", { p: [warning, finding], status: 2, shown: [line], hidden: ["0 findings"] });
    expect("a warning whose level SARIF leaves out counts", { p: [result("CS0168", null, "src/b.cs", 4, unused)], status: 2, shown: [line] });
    expect("an error in a findings file counts", { p: [result("CA2000", "error", "src/b.cs", 4, unused)], status: 2, shown: [`src/b.cs:4: CA2000 ${unused}`] });
    expect("-All fails on a compiler warning too", { p: [warning], args: ["-All"], status: 2, shown: [line] });
    expect("-Rule does not hide a compiler warning", { p: [warning, finding], args: ["-Rule", "S2000"], status: 2, shown: [line] });
    expect("a warning of a second project, without a location", {
        q: [result("CS8021", "warning", null, 0, "no value for\nRuntimeMetadataVersion")], status: 2,
        shown: ["(project):0: CS8021 no value for RuntimeMetadataVersion"],
    });
    const many = Array.from({ length: 20 }, (_, i) => result("CS0168", "warning", "src/b.cs", i + 1, unused));
    expect("the list is capped, and a finding of two projects counts once", {
        p: many, q: many.slice(0, 5), status: 2, shown: [`src/b.cs:1: CS0168 ${unused}`, `src/b.cs:15: CS0168 ${unused}`, "... and 5 more."], hidden: [`src/b.cs:16: CS0168`],
    });
    const error = `${join(repo, "src", "a.cs")}(3,5): error CS0029: Cannot convert [${join(repo, "src", "P", "P.csproj")}]`;
    expect("a compile error gives 2 and shows its line", {
        errors: [error, "Build FAILED.", `  ${error}`], status: 2,
        shown: ["src/a.cs:3: CS0029 Cannot convert"], hidden: ["findings in"],
    });
    expect("an analyzer that crashed still stops the check", { p: [result("AD0001", "warning", null, 0, "the analyzer threw")], status: 2, shown: ["sonar-check: P: the analyzer threw"] });
}

function write(repo, path, content) {
    mkdirSync(dirname(join(repo, path)), { recursive: true });
    writeFileSync(join(repo, path), content);
}
