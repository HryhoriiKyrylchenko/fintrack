#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the end-to-end suite: publishes the Api and the Web app and drives both in the installed browser.

.DESCRIPTION
    1. Publishes the Api and then the Web app (Release) into a folder of the temp folder, emptied first.
    2. Runs the explicit tests of tests/FinTrack.E2E.Tests. They start the published apps on free ports, on a
       throwaway database whose name they generate, and stop and drop all of it again.
       This script therefore has no database parameter, and it never uses an app that is already running.
    3. Prints the name of each database and the process IDs as soon as they are known, so that a run that was
       killed can be cleaned up by hand.
    4. Prints the logs, traces and screenshots of the run (TestResults/e2e, or FINTRACK_E2E_OUTPUT).
       A trace and a screenshot are kept only for a failed test.

    Needs MongoDB (FINTRACK_TEST_MONGO, default the local replica set), Azure Functions Core Tools, Azurite,
    and Edge on Windows or Chrome elsewhere (docs/LOCAL-SETUP.md).
    Never run this while another build or test run is in progress.

    Exit code: the test run's (0 passed, 2 a test failed, 8 no test matched); 1 when the suite did not run or
    left something behind.

.PARAMETER Filter
    Runs only the test classes whose name contains this text.

.PARAMETER SkipPublish
    Uses the apps that the last run published. They do not follow changes made since then.

.EXAMPLE
    pwsh scripts/run-e2e.ps1

.EXAMPLE
    pwsh scripts/run-e2e.ps1 -Filter StartTests -SkipPublish
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9_]+$')]
    [string] $Filter,

    [switch] $SkipPublish
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'FinTrack.Tools.psm1') -Force

$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = 'tests/FinTrack.E2E.Tests'
$publishFolder = Join-Path ([IO.Path]::GetTempPath()) 'fintrack-e2e-publish'
# Written after both apps are published, so a publish that failed half-way is never used.
$publishMarker = Join-Path $publishFolder 'published.txt'
$output = if ($env:FINTRACK_E2E_OUTPUT) { $env:FINTRACK_E2E_OUTPUT } else { Join-Path $repoRoot 'TestResults/e2e' }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($output)

function Write-Step([string] $Text) { Write-Host "==> $Text" -ForegroundColor Cyan }

function Stop-Script([string] $Text) {
    Write-Host $Text -ForegroundColor Red
    exit 1
}

# The session files: the suite keeps one per running database and deletes it after a complete cleanup.
function Get-SessionFile { return @(Get-ChildItem $output -Filter '*.session.json' -File | Sort-Object Name) }

# A session file's text, or "" when it is gone. Shares everything: the suite writes and deletes it meanwhile.
function Read-Session([string] $Path) {
    try {
        $stream = [IO.FileStream]::new($Path, 'Open', 'Read', 'ReadWrite, Delete')
        $reader = [IO.StreamReader]::new($stream)
        try { return $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
    }
    catch [IO.IOException], [UnauthorizedAccessException] {
        return ''
    }
}

# Prints each session file that is new or has changed since the last call.
function Show-NewSession([hashtable] $Seen) {
    foreach ($file in Get-SessionFile) {
        $text = Read-Session $file.FullName
        if ($text.EndsWith('}') -and $Seen[$file.Name] -ne $text) {
            $Seen[$file.Name] = $text
            Write-Host "    session: $text"
        }
    }
}

# The suite starts `func` and `azurite` (which needs `node`) from PATH: add the folder of a tool that is only
# in its install folder.
foreach ($tool in 'node', 'func', 'azurite') {
    $path = Find-Tool $tool
    if ($path -and -not (Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue)) {
        $env:PATH = (Split-Path -Parent $path) + [IO.Path]::PathSeparator + $env:PATH
    }
}

$dotnet = Find-Tool 'dotnet'
if (-not $dotnet) { Stop-Script 'dotnet was not found (docs/LOCAL-SETUP.md).' }

$null = New-Item -ItemType Directory -Force $output
$seen = @{}
$test = $null
$exitCode = 1
$callersPublish = $env:FINTRACK_E2E_PUBLISH
$callersOutput = $env:FINTRACK_E2E_OUTPUT

# From the repository root, so that global.json picks the SDK.
Push-Location $repoRoot
try {
    if ($SkipPublish) {
        if (-not (Test-Path $publishMarker)) {
            Stop-Script "Nothing is published in $publishFolder. Run this once without -SkipPublish."
        }
        Write-Step "Using the apps published at $((Get-Item $publishMarker).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    }
    else {
        # Files of an earlier publish must not stay beside the new ones.
        if (Test-Path $publishFolder) { Remove-Item $publishFolder -Recurse -Force }
        foreach ($app in @{ Project = 'src/Api/FinTrack.Api'; Folder = 'api' }, @{ Project = 'src/Web/FinTrack.Web'; Folder = 'web' }) {
            Write-Step "Publishing $($app.Project)"
            & $dotnet publish $app.Project --configuration Release --output (Join-Path $publishFolder $app.Folder) -v q -nologo
            if ($LASTEXITCODE -ne 0) { Stop-Script "Publishing $($app.Project) failed; see the output above." }
        }
        Set-Content $publishMarker $repoRoot
    }

    foreach ($file in Get-SessionFile) {
        $seen[$file.Name] = Read-Session $file.FullName
        Write-Host "An earlier run did not clean up, or another one is running ($($file.FullName)): $($seen[$file.Name])" -ForegroundColor Yellow
    }
    $earlier = @($seen.Keys)

    Write-Step 'Running the end-to-end tests'
    $env:FINTRACK_E2E_PUBLISH = $publishFolder
    $env:FINTRACK_E2E_OUTPUT = $output
    $arguments = @('test', '--project', $testProject, '--configuration', 'Release', '--explicit', 'only', '--output', 'Detailed',
        '--filter-not-class', '*.HarnessTests') # Not explicit: they would only be listed as skipped.
    if ($Filter) { $arguments += '--filter-class', "*$Filter*" }
    $startedAt = Get-Date
    $test = Start-Process $dotnet -ArgumentList $arguments -NoNewWindow -PassThru
    # Without the handle, ExitCode is empty after the process has ended.
    $null = $test.Handle
    while (-not $test.WaitForExit(500)) { Show-NewSession $seen }
    $exitCode = $test.ExitCode

    $files = @(Get-ChildItem $output -File | Where-Object { $_.LastWriteTime -ge $startedAt -and $_.Name -notlike '*.session.json' })
    Write-Step "Logs, traces and screenshots: $output"
    foreach ($file in $files) { Write-Host "    $($file.Name)" }
    if ($files | Where-Object Extension -EQ '.zip') {
        Write-Host "    Open a trace: pwsh $testProject/bin/Release/net10.0/playwright.ps1 show-trace <file>.zip"
    }

    $left = @(Get-SessionFile | Where-Object Name -NotIn $earlier)
    if ($left.Count -gt 0) {
        foreach ($file in $left) {
            Write-Host "The run did not clean up ($($file.FullName)): $(Read-Session $file.FullName)" -ForegroundColor Red
        }
        Write-Host 'Stop these processes if they still run, drop the database, then delete the file.' -ForegroundColor Red
        if ($exitCode -eq 0) { $exitCode = 1 }
    }
}
finally {
    # After Ctrl+C the tests, which got it too, still have to stop the Api and drop the database.
    if ($test -and -not $test.HasExited) {
        Write-Host 'Stopping: waiting for the cleanup of the tests.'
        if (-not $test.WaitForExit(60000)) { $test.Kill($true) }
        foreach ($file in Get-SessionFile) {
            Write-Host "Not cleaned up ($($file.FullName)): $(Read-Session $file.FullName)" -ForegroundColor Red
        }
    }
    $env:FINTRACK_E2E_PUBLISH = $callersPublish
    $env:FINTRACK_E2E_OUTPUT = $callersOutput
    Pop-Location
}

exit $exitCode
