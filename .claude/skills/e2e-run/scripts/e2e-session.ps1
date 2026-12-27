#Requires -Version 7.0
<#
.SYNOPSIS
    Starts and stops the app for an end-to-end run, on a database of its own that is dropped afterwards.

.DESCRIPTION
    start   Generates the database name fintrack_e2e_[<label>_]<yyyyMMddHHmmss>, starts
            scripts/run-local.ps1 on it in a process of its own (output in a log), waits until it is
            ready, proves that the Api is on that database, and returns while the app keeps running.
            The offline FX settings are used unless -LiveRates is given. After any failure it cleans
            up as stop does.
    status  Prints the session; exit 0 only when its process runs and the Api and the Web app answer.
    stop    Stops the session's process with its children, waits until the ports are free, drops the
            session's database and removes the session file. It can be run twice.

    The session is in .claude/state/e2e-session.json. No parameter and no environment variable can
    choose another database. mongosh runs inside this script, where the bash guard cannot see it, so
    the checks here protect the developer's real database.

    The MongoDB address is FINTRACK_TEST_MONGO, or mongodb://localhost:27017/?replicaSet=rs0; every
    host in it must be this machine.

.EXAMPLE
    pwsh .claude/skills/e2e-run/scripts/e2e-session.ps1 start -Label 32b
    pwsh .claude/skills/e2e-run/scripts/e2e-session.ps1 status
    pwsh .claude/skills/e2e-run/scripts/e2e-session.ps1 stop
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('start', 'status', 'stop')]
    [string] $Command,

    [string] $Label,

    [switch] $LiveRates
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
$stateDirectory = Join-Path $repoRoot '.claude/state'
$sessionFile = Join-Path $stateDirectory 'e2e-session.json'

$ApiPort = 7071
$WebPort = 5180
$ApiUrl = "http://localhost:$ApiPort/api/v1"
$WebUrl = "http://localhost:$WebPort/"
$StartupTimeout = [TimeSpan]::FromMinutes(9)
$DefaultMongo = 'mongodb://localhost:27017/?replicaSet=rs0'

# The only names this script creates, writes to or drops. Case-sensitive, and \z: nothing may follow.
function Assert-E2eName([string] $Name) {
    if ($Name -cnotmatch '^fintrack_e2e_[a-z0-9_]+\z') {
        throw "'$Name' is not the name of an end-to-end database (fintrack_e2e_*); nothing was done with it."
    }
}

function Assert-Loopback([string] $Address) {
    # The address is not repeated in the messages: it may hold a password.
    if ($Address -notmatch '^mongodb://(?:[^/?#@]*@)?(?<hosts>[^/?#@]+)(?:[/?]|$)' -or $Address -match '[?&;]proxyHost=') {
        throw 'The MongoDB address (FINTRACK_TEST_MONGO) is not a plain mongodb:// address of this machine.'
    }
    foreach ($entry in $Matches.hosts -split ',') {
        if ($entry -notmatch '^(?:localhost|127\.\d{1,3}\.\d{1,3}\.\d{1,3}|\[::1\])(?::\d{1,5})?\z') {
            throw "The MongoDB address (FINTRACK_TEST_MONGO) names a host that is not this machine: '$entry'."
        }
    }
}

# Runs JavaScript on one database, `target` in the script, and returns the last line it prints.
function Invoke-Mongo([string] $Address, [string] $Database, [string] $Script) {
    Assert-E2eName $Database
    Assert-Loopback $Address
    $output = @(& mongosh $Address --quiet --norc --eval "const target = db.getSiblingDB('$Database'); $Script" 2>&1)
    if ($LASTEXITCODE -ne 0) {
        throw "mongosh failed (exit $LASTEXITCODE): $($output -join ' ')"
    }
    return "$($output | Select-Object -Last 1)".Trim()
}

function Get-CollectionCount([string] $Address, [string] $Database) {
    $count = Invoke-Mongo $Address $Database 'print(target.getCollectionNames().length)'
    if ($count -notmatch '^\d+\z') { throw "mongosh answered something unexpected: $count" }
    return [int] $count
}

function Test-PortInUse([int] $Port) {
    $client = [System.Net.Sockets.TcpClient]::new()
    try { return $client.ConnectAsync('127.0.0.1', $Port).Wait(500) }
    catch { return $false }
    finally { $client.Dispose() }
}

function Test-Answers([string] $Url) {
    try {
        $null = Invoke-WebRequest $Url -SkipHttpErrorCheck -TimeoutSec 10
        return $true
    }
    catch {
        return $false
    }
}

function Get-StartMilliseconds([System.Diagnostics.Process] $Process) {
    return [DateTimeOffset]::new($Process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
}

# The process of that ID only when it also started at that time: an ID is used again after its process ends.
function Get-SameProcess([int] $Id, [long] $Start) {
    $process = Get-Process -Id $Id -ErrorAction Ignore
    if (-not $process) { return $null }
    try { $actual = Get-StartMilliseconds $process }
    catch { return $null }
    if ([Math]::Abs($actual - $Start) -gt 1000) { return $null }
    return $process
}

# Every process below $Root, as {id, start}. A "child" older than its parent has a reused parent ID.
function Get-Descendants([System.Diagnostics.Process] $Root) {
    $children = @{}
    foreach ($process in Get-Process) {
        try {
            $parent = $process.Parent
            if ($parent -and $process.StartTime -ge $parent.StartTime) {
                if (-not $children.ContainsKey($parent.Id)) { $children[$parent.Id] = [System.Collections.Generic.List[object]]::new() }
                $children[$parent.Id].Add($process)
            }
        }
        catch { Write-Verbose "No parent of $($process.Id): $($_.Exception.Message)" }
    }
    $queue = [System.Collections.Generic.Queue[int]]::new()
    $queue.Enqueue($Root.Id)
    while ($queue.Count -gt 0) {
        foreach ($child in @($children[$queue.Dequeue()])) {
            if (-not $child) { continue }
            $queue.Enqueue($child.Id)
            try { @{ id = $child.Id; start = Get-StartMilliseconds $child } }
            catch { Write-Verbose "Process $($child.Id) ended: $($_.Exception.Message)" }
        }
    }
}

function Read-Session {
    if (-not (Test-Path $sessionFile)) { return $null }
    $session = $null
    $reason = 'it holds no session.'
    try { $session = Get-Content $sessionFile -Raw | ConvertFrom-Json -AsHashtable }
    catch { $reason = $_.Exception.Message }
    if ($session -isnot [System.Collections.IDictionary]) { throw "$sessionFile cannot be read: $reason Look at it, stop the app by hand and delete the file." }
    return $session
}

# Written beside and then moved, so that the file is never half there. -Claim fails when there is one already.
function Write-Session([hashtable] $Session, [switch] $Claim) {
    $draft = "$sessionFile.$PID"
    [System.IO.File]::WriteAllText($draft, (($Session | ConvertTo-Json -Depth 4) -replace "`r", '') + "`n")
    try { [System.IO.File]::Move($draft, $sessionFile, -not $Claim) }
    finally { Remove-Item $draft -ErrorAction Ignore }
}

# Stops the session's process and drops its database. Returns $true when nothing of it is left.
function Stop-Session {
    $session = Read-Session
    if (-not $session) {
        Write-Host 'No end-to-end session: nothing to stop.'
        return $true
    }

    # Before anything is stopped or dropped: a file that names something else is not trusted at all.
    $database = [string] $session['database']
    $address = [string] $session['mongo']
    Assert-E2eName $database
    Assert-Loopback $address

    $known = @($session['children'])
    $targets = [System.Collections.Generic.List[object]]::new()
    $root = $null
    if ($session['processId']) { $root = Get-SameProcess $session['processId'] $session['processStart'] }
    if ($root) {
        $known += @(Get-Descendants $root)
        $targets.Add($root)
    }
    foreach ($entry in $known) {
        if (-not $entry) { continue }
        $process = Get-SameProcess $entry['id'] $entry['start']
        if ($process) { $targets.Add($process) }
    }

    foreach ($process in $targets) {
        try {
            if (-not $process.HasExited) { $process.Kill($true) }
        }
        catch { Write-Verbose "Stopping $($process.Id): $($_.Exception.Message)" }
    }
    $left = @($targets | Where-Object { -not $_.WaitForExit(30000) })
    if ($left.Count -gt 0) {
        Write-Host "These processes of the session could not be stopped: $(($left.Id | Sort-Object -Unique) -join ', '). The database $database is NOT dropped; stop them and run stop again." -ForegroundColor Red
        return $false
    }

    # The app must be gone before the drop, or the Api makes the database again.
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ($true) {
        $busy = @($ApiPort, $WebPort | Where-Object { Test-PortInUse $_ })
        if ($busy.Count -eq 0) { break }
        if ([DateTime]::UtcNow -gt $deadline) {
            Write-Host "Port $($busy -join ', ') is still in use by a process that is not the session's. The database $database is NOT dropped; free the port and run stop again." -ForegroundColor Red
            return $false
        }
        Start-Sleep -Seconds 1
    }

    $remaining = Invoke-Mongo $address $database 'target.dropDatabase(); print(target.getCollectionNames().length)'
    if ($remaining -ne '0') {
        Write-Host "The database $database is still there after the drop (mongosh: $remaining)." -ForegroundColor Red
        return $false
    }
    Remove-Item $sessionFile
    Write-Host "Stopped; $database is dropped."
    return $true
}

# Starts run-local.ps1 in a process that inherits no handle of this one: a caller that reads our output
# through a pipe would otherwise wait as long as the app runs.
function Start-App([string] $Log) {
    $pwsh = (Get-Process -Id $PID).Path
    $script = Join-Path $repoRoot 'scripts/run-local.ps1'
    if ($IsWindows) {
        # ShellExecute (no redirection here) passes no handles on; cmd redirects for the whole tree.
        $line = "`"$pwsh`" -NoProfile -NonInteractive -File `"$script`" > `"$Log`" 2>&1 < NUL"
        return Start-Process $env:ComSpec -ArgumentList "/d /s /c `"$line`"" -WorkingDirectory $repoRoot -WindowStyle Hidden -PassThru
    }
    # Start-Process joins its arguments into one string, which .NET on Unix splits at double quotes only;
    # ArgumentList keeps each as it is. sh puts the log and /dev/null in place of our streams before pwsh
    # runs, so the app holds no pipe of the caller, and it lives on when this script ends.
    $info = [System.Diagnostics.ProcessStartInfo]::new('/bin/sh')
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $repoRoot
    $line = 'exec "$0" -NoProfile -NonInteractive -File "$1" > "$2" 2>&1 < /dev/null'
    foreach ($argument in '-c', $line, $pwsh, $script, $Log) { $info.ArgumentList.Add($argument) }
    return [System.Diagnostics.Process]::Start($info)
}

function Start-Session {
    if ($Label -and $Label -cnotmatch '^[a-z0-9]{1,20}\z') {
        throw "-Label takes 1 to 20 of a to z and 0 to 9, not '$Label'."
    }
    $database = 'fintrack_e2e_' + $(if ($Label) { "${Label}_" }) + [DateTime]::Now.ToString('yyyyMMddHHmmss', [cultureinfo]::InvariantCulture)
    Assert-E2eName $database
    $address = if ($env:FINTRACK_TEST_MONGO) { $env:FINTRACK_TEST_MONGO } else { $DefaultMongo }
    Assert-Loopback $address

    if (Test-Path $sessionFile) { throw "There is a session already ($sessionFile): run stop first." }
    foreach ($port in $ApiPort, $WebPort) {
        if (Test-PortInUse $port) { throw "Port $port is already in use: another instance of the app runs." }
    }
    if ((Get-CollectionCount $address $database) -ne 0) { throw "The database $database exists already; try again." }

    New-Item -ItemType Directory -Force $stateDirectory | Out-Null
    $log = Join-Path $stateDirectory "$database.log"
    $session = @{
        database = $database; mongo = $address; processId = $null; processStart = $null; log = $log
        ownerId = [guid]::NewGuid().ToString(); startedAt = [DateTime]::UtcNow.ToString('o'); children = @()
    }
    # Claims the file, so that of two starts at once only one goes on.
    Write-Session $session -Claim

    $ready = $false
    try {
        $settings = @{
            'Mongo__ConnectionString' = $address
            'Mongo__DatabaseName' = $database
            'FinTrack__LocalOwnerId' = $session.ownerId
            'FxRates__BaseAddress' = $(if (-not $LiveRates) { 'http://127.0.0.1:9/' })
            'FxRates__Timeout' = $(if (-not $LiveRates) { '00:00:02' })
        }
        $before = @{}
        try {
            foreach ($name in $settings.Keys) {
                $before[$name] = [Environment]::GetEnvironmentVariable($name)
                [Environment]::SetEnvironmentVariable($name, $settings[$name])
            }
            $process = Start-App $log
        }
        finally {
            foreach ($name in $before.Keys) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
        }
        $session.processId = $process.Id
        $session.processStart = Get-StartMilliseconds $process
        Write-Session $session

        Write-Host "Starting the app on $database (log: $log)"
        $deadline = [DateTime]::UtcNow + $StartupTimeout
        while (-not ((Test-Path $log) -and (Select-String -Path $log -SimpleMatch 'FinTrack is running' -Quiet))) {
            if ($process.HasExited) { throw 'The app ended before it was ready.' }
            if ((Test-Path $log) -and (Select-String -Path $log -SimpleMatch 'Not ready after' -Quiet)) { throw 'The app did not become ready.' }
            if ([DateTime]::UtcNow -gt $deadline) { throw "The app was not ready after $($StartupTimeout.TotalMinutes) minutes." }
            Start-Sleep -Seconds 1
        }

        # The first request makes the indexes, so collections in this new database prove where the Api is.
        $answer = Invoke-WebRequest "$ApiUrl/settings" -SkipHttpErrorCheck -TimeoutSec 90
        $body = if ($answer.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($answer.Content) } else { [string] $answer.Content }
        if ([int] $answer.StatusCode -ne 404 -or $body -notmatch '"code"\s*:\s*"settings\.not_found"') {
            throw "GET /api/v1/settings on a new database answered $([int] $answer.StatusCode), not 404 settings.not_found: $body"
        }
        if ((Get-CollectionCount $address $database) -eq 0) {
            throw "The Api answers, but $database has no collections: it is on another database."
        }

        $session.children = @(Get-Descendants $process)
        Write-Session $session
        $ready = $true
    }
    finally {
        if (-not $ready) {
            if ($session.processId -and (Test-Path $log)) {
                Write-Host "--- the last lines of $log"
                Get-Content $log -Tail 30 | ForEach-Object { Write-Host $_ }
                Write-Host '---'
            }
            $null = Stop-Session
        }
    }

    Write-Host "Ready: $ApiUrl and $WebUrl" -ForegroundColor Green
    Write-Host "database: $database"
    Write-Host "log:      $log"
    Write-Host "session:  $sessionFile"
}

function Show-Session {
    $session = Read-Session
    if (-not $session) {
        Write-Host 'No end-to-end session.'
        return $false
    }
    Assert-E2eName ([string] $session['database'])
    Assert-Loopback ([string] $session['mongo'])
    $running = $session['processId'] -and (Get-SameProcess $session['processId'] $session['processStart'])
    $api = Test-Answers "$ApiUrl/health"
    $web = Test-Answers $WebUrl
    Write-Host "database: $($session['database'])"
    Write-Host "log:      $($session['log'])"
    Write-Host "process:  $($session['processId']) $(if ($running) { 'runs' } else { 'does not run' })"
    Write-Host "Api:      $(if ($api) { 'answers' } else { 'does not answer' }) ($ApiUrl)"
    Write-Host "Web:      $(if ($web) { 'answers' } else { 'does not answer' }) ($WebUrl)"
    return [bool] ($running -and $api -and $web)
}

try {
    if ($Command -ne 'start' -and ($Label -or $LiveRates)) { throw '-Label and -LiveRates belong to start.' }
    switch ($Command) {
        'start' { Start-Session }
        'status' { if (-not (Show-Session)) { exit 1 } }
        'stop' { if (-not (Stop-Session)) { exit 1 } }
    }
}
catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
exit 0
