#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the checks of the skill finish-step that need no judgement, and records the result as a gate.

.DESCRIPTION
    In this order: hygiene of the changed files (hygiene.mjs), the check of the guidance files and of the links in
    every document (guidance-check.mjs, always), the self-test of the Claude Code hooks, a parse check of changed
    PowerShell files, the Release build, the whole test suite and the Sonar rules. The first four all run, so that
    one round fixes them together; after a failure nothing is built, and the build steps stop at the first that fails.

    The self-test runs when a file that it covers changed or was deleted: a file under .claude/ other than
    Markdown, a script (.mjs) in scripts/dev, this script or sonar-check.ps1. One file that it reads does not start
    it: .github/workflows/scheduled.yml, read by one section; CI runs the self-test on every pull request.

    The Sonar check builds the Debug configuration, and it fails on that build's errors and on its compiler and
    analyzer warnings. It builds only when a C# or Razor file that still exists differs from main; when none does
    (a project file, Directory.Build.props, a resource or a deleted file changed, or -Full with no code changed),
    this script builds Debug itself, before the Sonar check.

    The builds, tests and Sonar are left out when only documentation, .claude, .github or scripts differ from
    main: no project reads those files. They are also left out when only documents (docs/, *.md in the root and in
    .claude/) changed since a run that did all of them and passed on the same code; that run's Sonar line is printed
    again. Scripts, hooks and settings are code here. A failed run takes that pass away. -Full runs everything.

    The result is stored for exactly this content (.claude/hooks/gate.mjs). A push needs it.
    At the end it prints the context size of the Claude Code session, when run in one.
    Sonar findings do not fail the run: fix them, or name the reason for each that stays.

    Never run this while another build or test run is in progress, or while the app runs.
    The tests need the local MongoDB (docs/LOCAL-SETUP.md).

    Exit code: 0 passed, 1 failed.

.EXAMPLE
    pwsh scripts/dev/verify.ps1
#>
[CmdletBinding()]
param(
    # Build, test and run Sonar even if no code changed, or only documents since the last full pass.
    [switch] $Full
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = Join-Path ([IO.Path]::GetTempPath()) "fintrack-verify/$(Get-Date -Format 'yyyyMMdd-HHmmss')-$PID"
$gate = Join-Path $repoRoot '.claude/hooks/gate.mjs'
$clock = [Diagnostics.Stopwatch]::StartNew()
$failed = $false
# The catch block reads these.
$tree = $null
$codeHash = $null
$recorded = $false
# Set only when Sonar ran; with no failure it marks a full run.
$sonarLine = $null

function Write-Result([string] $Name, [string] $Text) {
    Write-Host ('  {0,-14} {1}' -f $Name, $Text)
}

# Runs a program into its own log and returns its exit code and output. Every colour code is removed.
function Invoke-Logged([string] $Name, [scriptblock] $Command) {
    $log = Join-Path $logs "$Name.log"
    & $Command *> $log
    $code = $LASTEXITCODE
    return [pscustomobject]@{ Code = $code; Log = $log; Lines = @((Get-Content $log) -replace '\x1b\[[0-9;]*m', '') }
}

function Stop-Step([string] $Name, [string] $Text, [object[]] $Lines, [string] $Log) {
    Write-Result $Name "FAILED: $Text"
    $Lines | Select-Object -First 20 | ForEach-Object { Write-Host "    $_" }
    if ($Log) { Write-Host "    log: $Log" }
    $script:failed = $true
}

function Test-Build([string] $Configuration) {
    $name = "build $Configuration"
    $run = Invoke-Logged "build-$Configuration" { dotnet build FinTrack.sln -c $Configuration -tl:off -nologo }
    $warnings = $run.Lines | Select-String '^\s*(\d+) Warning\(s\)' | Select-Object -Last 1
    if ($run.Code -ne 0) {
        Stop-Step $name "exit $($run.Code)" @($run.Lines | Where-Object { $_ -match ': error ' } | Sort-Object -Unique) $run.Log
    }
    elseif (-not $warnings) { Stop-Step $name 'no summary in the log' @() $run.Log }
    elseif ([int] $warnings.Matches[0].Groups[1].Value -gt 0) {
        Stop-Step $name $warnings.Line.Trim() @($run.Lines | Where-Object { $_ -match ': warning ' } | Sort-Object -Unique) $run.Log
    }
    else { Write-Result $name '0 warnings' }
}

function Test-Suite {
    $run = Invoke-Logged 'tests' { dotnet test --solution FinTrack.sln -c Release --no-build }
    $counts = @{}
    foreach ($key in 'total', 'failed', 'skipped') {
        $line = $run.Lines | Select-String "^\s*${key}:\s*(\d+)" | Select-Object -Last 1
        $counts[$key] = $line ? [int] $line.Matches[0].Groups[1].Value : -1
    }
    if ($run.Code -ne 0 -or $counts.total -le 0 -or $counts.failed -ne 0) {
        Stop-Step 'tests' "exit $($run.Code), total $($counts.total), failed $($counts.failed)" @($run.Lines | Where-Object { $_ -match '^\s*failed\s' }) $run.Log
    }
    else { Write-Result 'tests' "total $($counts.total), failed 0, skipped $($counts.skipped)" }
}

function Test-Sonar([string] $Base) {
    $run = Invoke-Logged 'sonar' { pwsh -NoProfile -File scripts/dev/sonar-check.ps1 -Base $Base }
    if ($run.Code -notin 0, 1) {
        # Both reasons for exit code 2 end with their lines; sonar-check.ps1 prints no more than fit here.
        Stop-Step 'Sonar' 'the check did not run, or found a compiler error or warning' @($run.Lines | Where-Object { $_.Trim() } | Select-Object -Last 20) $run.Log
        return
    }
    $script:sonarLine = [string] ($run.Lines | Select-Object -Last 1)
    Write-Result 'Sonar' $script:sonarLine
    if ($run.Code -eq 1) { $run.Lines | Select-Object -SkipLast 1 | Select-Object -First 40 | ForEach-Object { Write-Host "    $_" } }
}

Push-Location $repoRoot
try {
    New-Item -ItemType Directory -Force $logs | Out-Null
    $hashes = @(-split "$(node $gate hashes)")
    if ($LASTEXITCODE -ne 0 -or $hashes.Count -ne 2) { throw 'the content hash could not be made (gate.mjs hashes).' }
    $tree, $codeHash = $hashes

    $base = git rev-parse --verify --quiet origin/main
    if (-not $base) { $base = 'main' }
    $mergeBase = git merge-base $base HEAD
    if ($LASTEXITCODE -ne 0) { throw 'no common commit with main.' }
    # Without rename detection: a code file moved to docs/ must show as a code file that is gone.
    $tracked = @(git -c core.quotePath=false diff --name-only --no-renames $mergeBase)
    if ($LASTEXITCODE -ne 0) { throw 'git diff failed.' }
    $untracked = @(git -c core.quotePath=false ls-files --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed.' }
    $changed = $tracked + $untracked
    $code = @($changed | Where-Object { $_ -notmatch '^(docs|\.claude|\.github|scripts)/' -and $_ -notmatch '^([^/]+\.md|\.gitignore)$' })
    Write-Host "verify: $($changed.Count) changed files, $($code.Count) of them code; content $($tree.Substring(0, 12))"

    # Cheap checks first; all of them run, so that one round fixes everything.
    $run = Invoke-Logged 'hygiene' { node scripts/dev/hygiene.mjs $mergeBase }
    if ($run.Code -ne 0) { Stop-Step 'hygiene' "exit $($run.Code)" $run.Lines $run.Log }
    else {
        Write-Result 'hygiene' 'clean'
        $run.Lines | Where-Object { $_ -like 'note:*' } | ForEach-Object { Write-Host "    $_" }
    }

    # Also when only documents changed: they need it most.
    $run = Invoke-Logged 'guidance' { node scripts/dev/guidance-check.mjs }
    if ($run.Code -ne 0) { Stop-Step 'guidance' "exit $($run.Code)" $run.Lines $run.Log }
    else { Write-Result 'guidance' ($run.Lines | Select-Object -Last 1) }

    # Only what the self-test runs and reads can change its result; a deleted file is in the list too. Left out on
    # purpose: .github/workflows/scheduled.yml, which one section reads and CI checks on every pull request.
    if ($Full -or @($changed -match '^(\.claude/(?!.*\.md$)|scripts/dev/([^/]+\.mjs|verify\.ps1|sonar-check\.ps1)$)').Count -gt 0) {
        $run = Invoke-Logged 'hooks' { node .claude/hooks/test-hooks.mjs }
        if ($run.Code -ne 0) { Stop-Step 'hooks' "exit $($run.Code)" $run.Lines $run.Log }
        else { Write-Result 'hooks' ($run.Lines | Select-Object -Last 1) }
    }

    $scripts = @($changed | Where-Object { $_ -match '\.psm?1$' -and (Test-Path $_) })
    $parseErrors = @(foreach ($file in $scripts) {
            $errors = $null
            [void] [Management.Automation.Language.Parser]::ParseFile((Resolve-Path $file).Path, [ref] $null, [ref] $errors)
            $errors | ForEach-Object { "${file}:$($_.Extent.StartLineNumber): $($_.Message)" }
        })
    if ($parseErrors.Count -gt 0) { Stop-Step 'PowerShell' 'does not parse' $parseErrors '' }
    elseif ($scripts.Count -gt 0) { Write-Result 'PowerShell' "$($scripts.Count) changed files parse" }

    # The time and the Sonar line of a full pass on this code, or nothing.
    $lastFull = @()
    if (-not $Full -and $code.Count -gt 0) { $lastFull = @(node $gate full-pass $codeHash) }

    if (-not $Full -and $code.Count -eq 0) {
        Write-Result 'build, tests' 'left out: no code differs from main (-Full runs them)'
    }
    elseif ($lastFull.Count -eq 2) {
        Write-Result 'build, tests' "left out: only documents changed since the full pass of $($lastFull[0]) (-Full runs them)"
        # Findings do not fail a run, so those of that pass must stay in sight.
        Write-Result 'Sonar' "left out; that pass said: $($lastFull[1])"
    }
    else {
        # One after the other: two builds at once fail with CS2012.
        if (-not $failed) { Test-Build 'Release' }
        if (-not $failed) { Test-Suite }
        # The Sonar check builds Debug only for a changed C# or Razor file. Asked of git as Get-ChangedFiles in
        # sonar-check.ps1 does, not of the disk: a file that git no longer lists can still be there.
        $present = @(git -c core.quotePath=false diff --name-only --diff-filter=d $mergeBase)
        if ($LASTEXITCODE -ne 0) { throw 'git diff failed.' }
        $sonarBuilds = @(($present + $untracked) -match '\.(cs|razor)$').Count -gt 0
        if (-not $failed -and -not $sonarBuilds) { Test-Build 'Debug' }
        if (-not $failed) { Test-Sonar $mergeBase }
    }

    $fullPass = @()
    if (-not $failed -and $sonarLine) { $fullPass = 'full', $sonarLine }
    node $gate record ($failed ? 'fail' : 'pass') $tree $codeHash @fullPass
    $recorded = $true
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}
catch {
    Write-Host "verify: could not run: $_ (line $($_.InvocationInfo.ScriptLineNumber))"
    $failed = $true
    # A crash is a failed run: without a record it is missing from the gate's state and from the log.
    if ($tree -and -not $recorded) {
        try { node $gate record fail $tree $codeHash }
        catch { Write-Host "verify: the failure could not be recorded: $_" }
    }
}
finally {
    Pop-Location
}

Write-Host ('verify: {0} after {1:m\:ss}; logs: {2}' -f ($failed ? 'FAILED' : 'PASSED'), $clock.Elapsed, $logs)
# Only a hint: it must not change the result.
try { node $gate context }
catch { Write-Verbose "no context size: $_" }
exit ($failed ? 1 : 0)
