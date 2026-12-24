#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the Sonar C# rules over the solution and lists the findings.

.DESCRIPTION
    Builds FinTrack.sln with the Sonar analyzer added, into its own folder outside the repository, so
    the normal bin and obj folders do not change. By default only findings in files that differ from
    the base branch (committed, uncommitted or untracked) are listed; -All lists every file.

    The analyzer comes from the local NuGet cache. It is a developer tool and not a dependency: its
    licence is not permissive, so never add it to a project (sonar.targets).
    -Download fetches the pinned version from nuget.org into that cache.

    Rules that do not suit this code are left out ($ignoredRules below, each with its reason); -Rule
    shows them anyway.

    Exit code: 0 no findings, 1 findings, 2 the check could not run.

.EXAMPLE
    pwsh scripts/dev/sonar-check.ps1
.EXAMPLE
    pwsh scripts/dev/sonar-check.ps1 -All -Summary
#>
[CmdletBinding()]
param(
    # List findings in every file, not only the changed ones.
    [switch] $All,
    # Count the findings per rule instead of listing them.
    [switch] $Summary,
    # List only these rules, ignored ones included, for example S3358,S6966. Only rules that the analyzer
    # enables by default run; any other rule stops the check.
    [string[]] $Rule = @(),
    # The branch the changed files are compared with.
    [string] $Base = 'main',
    # Fetch the analyzer when it is not in the NuGet cache.
    [switch] $Download
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$analyzerVersion = '10.38.0.16364'
# Left out unless asked for with -Rule: a path prefix ('' is all of the code) and the reason, which must hold for all of it.
$ignoredRules = @{
    S2094 = @{ Path = ''; Reason = 'empty types are deliberate markers (AssemblyMarker)' }
    S2365 = @{ Path = ''; Reason = 'properties that compute a list are deliberate' }
    S3267 = @{ Path = ''; Reason = 'a foreach with a condition or a member access is as clear as LINQ' }
    S3358 = @{ Path = ''; Reason = 'nested conditional expressions are used throughout' }
    S6966 = @{ Path = 'src/Tools/'; Reason = 'console output of a command-line tool' }
}
# "pwsh <file> -Rule S1,S2" passes one string.
$Rule = @($Rule | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
# One folder per analyzer version: an unchanged project would otherwise keep the old version's findings.
$output = Join-Path ([IO.Path]::GetTempPath()) "fintrack-sonar/$analyzerVersion"

function Stop-Check([string] $Message) {
    [Console]::Error.WriteLine("sonar-check: $Message")
    exit 2
}

function Get-AnalyzerPath {
    $cache = $env:NUGET_PACKAGES ? $env:NUGET_PACKAGES : (Join-Path $HOME '.nuget/packages')
    $folder = Join-Path $cache "sonaranalyzer.csharp/$analyzerVersion"
    $dll = Join-Path $folder 'analyzers/SonarAnalyzer.CSharp.dll'
    if (Test-Path $dll) { return $dll }
    if (-not $Download) {
        Stop-Check "the analyzer $analyzerVersion is not in the NuGet cache. Run again with -Download to fetch it from nuget.org."
    }

    # Restored through a throwaway project, so NuGet checks the package's signature and hash.
    $project = Join-Path $output 'download/download.csproj'
    New-Item -ItemType Directory -Force (Split-Path $project) | Out-Null
    Set-Content $project @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="SonarAnalyzer.CSharp" Version="[$analyzerVersion]" /></ItemGroup>
</Project>
"@
    dotnet restore $project | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dll)) { Stop-Check 'the analyzer could not be downloaded.' }
    return $dll
}

# Sonar does not know that CsCheck's Sample fails the test when the property returns false.
function Test-CsCheckProperty([string] $File, [int] $Line) {
    foreach ($text in (Get-Content (Join-Path $repoRoot $File) | Select-Object -Skip ($Line - 1) -First 9)) {
        if ($text.Contains('.Sample(')) { return $true }
        # The next test: what follows is not part of this one.
        if ($text -match '^\s*\[(Fact|Theory)\b') { return $false }
    }
    return $false
}

function Get-ChangedFiles {
    $mergeBase = git merge-base $Base HEAD
    if ($LASTEXITCODE -ne 0) { Stop-Check "no common commit with '$Base'." }
    $tracked = @(git -c core.quotePath=false diff --name-only --diff-filter=d $mergeBase)
    if ($LASTEXITCODE -ne 0) { Stop-Check 'git diff failed.' }
    $untracked = @(git -c core.quotePath=false ls-files --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { Stop-Check 'git ls-files failed.' }
    return $tracked + $untracked
}

Push-Location $repoRoot
try {
    $analyzer = Get-AnalyzerPath

    $changed = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if (-not $All) {
        foreach ($file in Get-ChangedFiles) {
            if ($file -match '\.(cs|razor)$') { [void] $changed.Add($file) }
        }
        if ($changed.Count -eq 0) {
            Write-Host "sonar-check: no C# or Razor file differs from $Base."
            exit 0
        }
    }

    New-Item -ItemType Directory -Force $output | Out-Null
    $log = Join-Path $output 'build.log'
    # An unchanged project is not compiled again and keeps its findings file from the last run.
    dotnet build FinTrack.sln -c Debug --artifacts-path (Join-Path $output 'artifacts') `
        "-p:CustomAfterMicrosoftCommonTargets=$(Join-Path $PSScriptRoot 'sonar.targets')" `
        "-p:SonarAnalyzerDll=$analyzer" *> $log
    if ($LASTEXITCODE -ne 0) {
        Get-Content $log | Select-String ': error ' | Select-Object -First 10 | Out-Host
        Stop-Check "the build failed; log: $log"
    }

    # One findings file per project, or some project was not checked.
    $findings = @{}
    # Untracked projects too: the check runs before a commit.
    $projects = @(git -c core.quotePath=false ls-files --cached --others --exclude-standard '*.csproj' | Where-Object { Test-Path $_ })
    if ($LASTEXITCODE -ne 0 -or $projects.Count -eq 0) { Stop-Check 'no projects found.' }
    foreach ($project in $projects) {
        $name = [IO.Path]::GetFileNameWithoutExtension($project)
        $sarif = Join-Path $output "artifacts/obj/$name/debug/sonar.sarif"
        if (-not (Test-Path $sarif)) { Stop-Check "no findings file for $name ($sarif)." }

        $run = (Get-Content $sarif -Raw | ConvertFrom-Json -AsHashtable).runs[0]
        $enabled = @($run.tool.driver.rules | Where-Object {
                $_.id -match '^S\d+$' -and -not ($_.ContainsKey('defaultConfiguration') -and $_.defaultConfiguration.ContainsKey('enabled') -and -not $_.defaultConfiguration.enabled)
            } | ForEach-Object { $_.id })
        if ($enabled.Count -eq 0) { Stop-Check "the analyzer did not run for $name." }
        $notRun = @($Rule | Where-Object { $_ -notin $enabled })
        if ($notRun.Count -gt 0) { Stop-Check "unknown rule, or one the analyzer does not enable by default: $($notRun -join ', ')." }

        foreach ($result in $run.results) {
            # A rule crashed or the analyzer did not load: no findings would then mean nothing.
            if ($result.ruleId -in 'AD0001', 'CS8032', 'CS8034', 'CS9057') { Stop-Check "${name}: $($result.message.text)" }
            if ($result.ruleId -notmatch '^S\d+$' -or $result.ContainsKey('suppressions')) { continue }
            if ($Rule.Count -gt 0 -and $result.ruleId -notin $Rule) { continue }

            $file = '(project)'
            $line = 0
            if ($result.ContainsKey('locations') -and $result.locations.Count -gt 0) {
                $location = $result.locations[0].physicalLocation
                $path = [Uri]::new($location.artifactLocation.uri).LocalPath
                $file = [IO.Path]::GetRelativePath($repoRoot, $path).Replace('\', '/')
                $line = $location.region.startLine
            }
            $ignored = $ignoredRules[$result.ruleId]
            if ($Rule.Count -eq 0 -and $ignored -and $file.StartsWith($ignored.Path)) { continue }
            if (-not $All -and -not $changed.Contains($file)) { continue }

            if ($result.ruleId -eq 'S2699' -and (Test-CsCheckProperty $file $line)) { continue }

            # A file linked into several projects is reported once.
            $findings["$file|$line|$($result.ruleId)|$($result.message.text)"] = [pscustomobject]@{
                File = $file; Line = $line; Rule = $result.ruleId; Message = $result.message.text
            }
        }
    }

    $sorted = @($findings.Values | Sort-Object File, Line, Rule)
    if ($Summary) {
        $sorted | Group-Object Rule | Sort-Object Count -Descending | ForEach-Object {
            Write-Host ('{0,5}  {1,-6} {2}' -f $_.Count, $_.Name, $_.Group[0].Message)
        }
    }
    else {
        foreach ($finding in $sorted) {
            Write-Host "$($finding.File):$($finding.Line): $($finding.Rule) $($finding.Message)"
        }
    }

    $scope = $All ? 'all files' : "$($changed.Count) changed files"
    Write-Host "sonar-check: $($sorted.Count) findings in $scope."
    exit ($sorted.Count -gt 0 ? 1 : 0)
}
catch {
    # An unexpected error is "could not run" (2), never "findings" (1).
    Stop-Check "$_ (line $($_.InvocationInfo.ScriptLineNumber))"
}
finally {
    Pop-Location
}
