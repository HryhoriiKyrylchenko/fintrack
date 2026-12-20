#Requires -Version 7.2
<#
.SYNOPSIS
    Backs up one FinTrack database with mongodump, keeps the newest backups, or restores one.

.DESCRIPTION
    Two modes.

    BACKUP (default)
    Dumps the database into <Destination>\yyyy-MM-dd_HHmm (local time) with mongodump. The dump is
    written to <name>.partial first, gets a marker file fintrack-backup.json (database, time, tool
    version, and ledgerHeads: the collection, id and version of every *_ledger_heads document, which
    the migration tool's --apply compares with the database; never the connection string) and is renamed to <name> only when it is complete, so a
    folder without ".partial" is a finished backup. Afterwards the newest -Keep backups of the same
    database in the destination are kept and older ones are deleted. Only folders that this script
    could have made are ever deleted (name pattern, valid date, marker of the same database);
    files and anything else are never touched. The destination must already exist (it is never
    created, so a typo or a missing drive fails) and must be outside the repository (compared as
    text: a junction or a substituted drive that leads into the repository is not detected). An
    unfinished <name>.partial folder left by an interrupted run is reported, never deleted.

    A backup never needs the app stopped. Every command commits in one transaction that raises the
    version of the context's ledger head (ARCHITECTURE and CLAUDE.md rule 7). The script reads
    those versions before and after the dump; if they differ, a commit landed during the dump, so
    the dump is discarded and taken again (after 2 s, then after 5 s; three attempts at most).
    A dump whose versions did not change is a consistent copy of one moment, and the app keeps
    working while it is taken.

    Each backup run that gets past the destination checks appends one line to
    <Destination>\backup-local.log: time (UTC), mode, database, result. Earlier refusals (no or a
    missing destination, a bad name) and restores are not logged. The connection string is never
    written there or printed with credentials.

    RESTORE (-Restore <folder>)
    Restores a backup folder (one made by this script, or a plain mongodump --out folder holding
    one database subfolder). By default it restores SIDE BY SIDE into a new database named
    <source>_restored_<backup time> and never touches existing data; it refuses when that database
    already exists. With -TargetDatabase <name> it restores into that name instead. When the
    target database exists, the restore replaces it completely: it is allowed only while nothing
    listens on 127.0.0.1:7071 (the Api), only in an interactive console (never with redirected
    input or -NonInteractive), and only after you type the target database name exactly. To
    restore over the real database, give -TargetDatabase fintrack explicitly after stopping the
    app. admin, local and config are never a target.

    Needs the MongoDB Database Tools (mongodump, mongorestore) and mongosh. The tools are looked up
    on PATH, then in C:\Program Files\MongoDB\Tools\<version>\bin (newest first), or only in
    -ToolsDirectory when it is given. Download: https://www.mongodb.com/try/download/database-tools

    Scheduling is not done by this script; run it from Task Scheduler or cron (see the examples).

.PARAMETER Destination
    Backup mode. Folder that receives the backups. Default: the FINTRACK_BACKUP_DIR environment
    variable. Without either the script stops with exit code 1. The folder must exist and must not
    be the repository or inside it.

.PARAMETER Database
    Backup mode. Name of the database to back up. Default: fintrack. Letters, digits, underscore and
    hyphen only, 1 to 63 characters.

.PARAMETER Keep
    How many backups of the database to keep in the destination, 1 to 1000. Default: 10. Applied only
    after a successful backup.

.PARAMETER Uri
    Connection string of the MongoDB server. Default: mongodb://localhost:27017/?replicaSet=rs0.
    It is never printed with credentials.

.PARAMETER ToolsDirectory
    Optional. Look for mongodump and mongorestore only in this folder (instead of PATH and the
    default install folders).

.PARAMETER Restore
    Restore mode. The backup folder to restore (for example D:\FinTrackBackups\2026-12-06_1430).

.PARAMETER TargetDatabase
    Restore mode. Database to restore into. Default: <source>_restored_<backup time>. An existing
    database is replaced only after the confirmation described above.

.OUTPUTS
    Messages on the console. Exit code 0 on success; 1 on any failure, refusal or declined
    confirmation. A backup whose old backups could not be removed is kept, logged as ok, and still
    ends with 1.

.EXAMPLE
    pwsh scripts/backup-local.ps1 -Destination D:\FinTrackBackups

.EXAMPLE
    # As Task Scheduler runs it (FINTRACK_BACKUP_DIR is set for the user; keep 30 backups):
    pwsh -NoProfile -NonInteractive -File C:\path\to\FinTrack\scripts\backup-local.ps1 -Keep 30

.EXAMPLE
    # Restore side by side into fintrack_restored_2026-12-06_1430 (existing data is not touched):
    pwsh scripts/backup-local.ps1 -Restore D:\FinTrackBackups\2026-12-06_1430

.EXAMPLE
    # Restore in place over the real database (stop the app first; you must type the name):
    pwsh scripts/backup-local.ps1 -Restore D:\FinTrackBackups\2026-12-06_1430 -TargetDatabase fintrack
#>
[CmdletBinding(DefaultParameterSetName = 'Backup')]
param(
    [Parameter(ParameterSetName = 'Backup')]
    [string] $Destination = $env:FINTRACK_BACKUP_DIR,

    [Parameter(ParameterSetName = 'Backup')]
    [string] $Database = 'fintrack',

    [Parameter(ParameterSetName = 'Backup')]
    [ValidateRange(1, 1000)]
    [int] $Keep = 10,

    [string] $Uri = 'mongodb://localhost:27017/?replicaSet=rs0',

    [string] $ToolsDirectory,

    [Parameter(Mandatory, ParameterSetName = 'Restore')]
    [string] $Restore,

    [Parameter(ParameterSetName = 'Restore')]
    [string] $TargetDatabase
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'FinTrack.Tools.psm1') -Force

$repoRoot = [System.IO.Path]::TrimEndingDirectorySeparator([System.IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)))
$NamePattern = '^[A-Za-z0-9_-]{1,63}$'
$FolderPattern = '^\d{4}-\d{2}-\d{2}_\d{4}$'
$FolderFormat = 'yyyy-MM-dd_HHmm'
$MarkerName = 'fintrack-backup.json'
$LogName = 'backup-local.log'
$ApiPort = 7071
$Invariant = [System.Globalization.CultureInfo]::InvariantCulture
$pathComparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }

# State shared by the helpers.
$script:LogFile = $null       # set once the destination is validated (backup mode)
$script:LogMode = 'backup'
$script:LogDatabase = '-'
$script:PartialPath = $null   # the .partial folder of the running attempt, removed on failure
$script:DestinationPath = $null
$script:SafeUri = Get-SafeUri $Uri
$script:Mongosh = $null
$script:ExplicitTarget = $PSBoundParameters.ContainsKey('TargetDatabase')

function Write-Step([string] $Text) { Write-Host "==> $Text" -ForegroundColor Cyan }

function Test-SamePath([string] $Left, [string] $Right) {
    return [string]::Equals(
        [System.IO.Path]::TrimEndingDirectorySeparator($Left),
        [System.IO.Path]::TrimEndingDirectorySeparator($Right),
        $pathComparison)
}

# True when $Path is $Root or inside it, compared by whole path segments.
function Test-InsideOrEqual([string] $Path, [string] $Root) {
    $path = [System.IO.Path]::TrimEndingDirectorySeparator($Path)
    $root = [System.IO.Path]::TrimEndingDirectorySeparator($Root)
    if ([string]::Equals($path, $root, $pathComparison)) { return $true }
    $prefix = $root + [System.IO.Path]::DirectorySeparatorChar
    $prefixAlt = $root + [System.IO.Path]::AltDirectorySeparatorChar
    return $path.StartsWith($prefix, $pathComparison) -or $path.StartsWith($prefixAlt, $pathComparison)
}

# Appends one line to the log in backup mode. A failure to log never hides the real result.
function Write-Log([string] $Result) {
    if (-not $script:LogFile) { return }
    $line = '{0} {1} {2} {3}' -f [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", $Invariant), $script:LogMode, $script:LogDatabase, ($Result -replace '\s+', ' ')
    try { Add-Content -LiteralPath $script:LogFile -Value $line -Encoding utf8NoBOM }
    catch { Write-Host "Could not write the log: $($_.Exception.Message)" -ForegroundColor Yellow }
}

# Removes the .partial folder of this run, only when it sits directly in the destination.
function Remove-Partial {
    $partial = $script:PartialPath
    if (-not $partial -or -not (Test-Path -LiteralPath $partial)) { return }
    $parent = [System.IO.Path]::GetDirectoryName([System.IO.Path]::TrimEndingDirectorySeparator($partial))
    if (-not $script:DestinationPath -or -not (Test-SamePath $parent $script:DestinationPath)) {
        Write-Host "Not removing ${partial}: it is not directly in the destination." -ForegroundColor Red
        return
    }
    Remove-Item -LiteralPath $partial -Recurse -Force
    $script:PartialPath = $null
}

# Prints the reason, cleans up, logs and ends the script with exit code 1.
function Stop-Run([string] $Reason) {
    Write-Host $Reason -ForegroundColor Red
    try { Remove-Partial } catch { Write-Host "Could not remove the partial backup: $($_.Exception.Message)" -ForegroundColor Red }
    Write-Log "failed: $Reason"
    exit 1
}

function Test-DatabaseName([string] $Name, [string] $What) {
    if ($Name -notmatch $NamePattern) {
        Stop-Run "$What '$Name' is not allowed: use 1 to 63 letters, digits, underscore or hyphen."
    }
    if ($Name -in 'admin', 'local', 'config') {
        Stop-Run "$What '$Name' is a MongoDB system database; it is never backed up or replaced here."
    }
}

# A path as PowerShell's current location resolves it (not the process's working directory), so the
# folder that is checked is the folder that is used.
function Resolve-UserPath([string] $Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    return [System.IO.Path]::TrimEndingDirectorySeparator($full)
}

function Get-ToolsMissingMessage([string] $Tool) {
    if ($ToolsDirectory) { $where = "in -ToolsDirectory ($ToolsDirectory)" }
    elseif ($IsWindows) { $where = 'on PATH or in C:\Program Files\MongoDB\Tools\<version>\bin' }
    else { $where = 'on PATH or in /usr/local/bin, /usr/bin, /opt/homebrew/bin' }
    return "$Tool was not found $where. Install the MongoDB Database Tools: https://www.mongodb.com/try/download/database-tools"
}

function Find-MongoTool([string] $Tool) {
    if ($ToolsDirectory) {
        $extensions = if ($IsWindows) { @('.exe') } else { @('') }
        foreach ($extension in $extensions) {
            $candidate = Join-Path $ToolsDirectory ($Tool + $extension)
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        }
        return $null
    }
    return Find-Tool $Tool
}

# Adds a short server selection time-out so an unreachable server fails in seconds, not in 30 s.
function Get-ProbeUri {
    if ($Uri -match '\?') { return "$Uri&serverSelectionTimeoutMS=5000" }
    if ($Uri -match '^mongodb(\+srv)?://[^/]+$') { return "$Uri/?serverSelectionTimeoutMS=5000" }
    return "${Uri}?serverSelectionTimeoutMS=5000"
}

# Runs a mongosh script that prints one JSON line and returns it parsed. $null when mongosh fails.
# The scripts have no double quotes and no cmd metacharacters, so they survive native argument passing.
function Invoke-MongoshJson([string] $Script) {
    try {
        $output = & $script:Mongosh (Get-ProbeUri) --quiet --norc --eval $Script 2>&1 | Out-String
        $exit = $LASTEXITCODE
    }
    catch {
        return $null
    }
    if ($exit -ne 0) { return $null }
    $json = $output -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') -or $_.TrimStart().StartsWith('[') } | Select-Object -Last 1
    if (-not $json) { return $null }
    try { return $json | ConvertFrom-Json } catch { return $null }
}

# Number of collections of a database, and the ledger heads (collection, id, version): as one text for the
# consistency check, and as records for the marker's ledgerHeads (plan 2 C23: the migration tool compares them).
function Get-LedgerState([string] $Name) {
    $js = "const d=db.getSiblingDB('$Name');const names=d.getCollectionNames();const heads=[];const records=[];" +
        "names.filter(function(n){return n.endsWith('_ledger_heads')}).forEach(function(n){" +
        "d.getCollection(n).find({}).forEach(function(x){heads.push(n+':'+String(x._id)+':'+String(x.version));" +
        "records.push({collection:n,id:String(x._id),version:String(x.version)})})});" +
        "heads.sort();print(JSON.stringify({collections:names.length,heads:heads,records:records}))"
    $state = Invoke-MongoshJson $js
    if (-not $state) { return $null }
    $records = @(@($state.records) | ForEach-Object {
            [pscustomobject] @{ Collection = [string] $_.collection; Id = [string] $_.id; Version = [long]::Parse([string] $_.version, $Invariant) }
        } | Sort-Object -Property Collection, Id -CaseSensitive)
    return [pscustomobject] @{ Collections = [int] $state.collections; Heads = (@($state.heads) -join "`n"); Records = $records }
}

# The marker fintrack-backup.json as text: LF line endings and a final LF. ledgerHeads lists every *_ledger_heads document
# ({ collection, id, version }) as the consistency check read it; FinTrack.Tools.Migrate --apply requires it (plan 2 C23).
function New-MarkerText([string] $Database, [string] $Name, [string] $ToolVersion, [object[]] $Heads) {
    $ledgerHeads = [object[]] @($Heads | ForEach-Object {
            [ordered] @{ collection = $_.Collection; id = $_.Id; version = $_.Version }
        })
    $marker = [ordered] @{
        database         = $Database
        createdAt        = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", $Invariant)
        localName        = $Name
        mongodumpVersion = $ToolVersion
        ledgerHeads      = $ledgerHeads
    }
    return (($marker | ConvertTo-Json -Depth 5) -replace "`r`n", "`n") + "`n"
}

function Get-CollectionCount([string] $Name) {
    $js = "print(JSON.stringify({collections:db.getSiblingDB('$Name').getCollectionNames().length}))"
    $state = Invoke-MongoshJson $js
    if (-not $state) { Stop-Run "Could not read the database list from $script:SafeUri with mongosh; is MongoDB running?" }
    return [int] $state.collections
}

function Test-PortInUse([int] $Port) {
    $client = [System.Net.Sockets.TcpClient]::new()
    try { return $client.ConnectAsync('127.0.0.1', $Port).Wait(500) }
    catch { return $false }
    finally { $client.Dispose() }
}

function Get-MarkerOrNull([string] $Folder) {
    $markerPath = Join-Path $Folder $MarkerName
    if (-not (Test-Path -LiteralPath $markerPath -PathType Leaf)) { return $null }
    try { return Get-Content -LiteralPath $markerPath -Raw | ConvertFrom-Json }
    catch { return $null }
}

function Test-FolderName([string] $Name) {
    $parsed = [DateTime]::MinValue
    return ($Name -match $FolderPattern) -and [DateTime]::TryParseExact($Name, $FolderFormat, $Invariant, [System.Globalization.DateTimeStyles]::None, [ref] $parsed)
}

# Deletes the older backups of this database; returns the names deleted.
function Remove-OldBackups([string] $Database, [string] $Current) {
    $deleted = [System.Collections.Generic.List[string]]::new()
    $candidates = Get-ChildItem -LiteralPath $script:DestinationPath -Directory |
        Where-Object { -not $_.Attributes.HasFlag([System.IO.FileAttributes]::ReparsePoint) } |
        Where-Object { Test-FolderName $_.Name } |
        Where-Object {
            $marker = Get-MarkerOrNull $_.FullName
            $marker -and ($marker.PSObject.Properties.Name -contains 'database') -and ($marker.database -ceq $Database)
        } |
        Sort-Object Name -Descending

    foreach ($folder in @($candidates | Select-Object -Skip $Keep)) {
        if ($folder.Name -eq $Current) { continue }
        $parent = [System.IO.Path]::GetDirectoryName([System.IO.Path]::TrimEndingDirectorySeparator($folder.FullName))
        if (-not (Test-SamePath $parent $script:DestinationPath)) { throw "Refusing to delete $($folder.FullName): it is not directly in the destination." }
        Remove-Item -LiteralPath $folder.FullName -Recurse -Force
        $deleted.Add($folder.Name)
    }
    return $deleted
}

function Invoke-Backup {
    Test-DatabaseName $Database 'Database name'
    $script:LogDatabase = $Database

    if (-not $Destination) {
        Stop-Run 'No destination: pass -Destination <folder> or set the FINTRACK_BACKUP_DIR environment variable.'
    }
    $destinationFull = Resolve-UserPath $Destination
    if (-not (Test-Path -LiteralPath $destinationFull -PathType Container)) {
        Stop-Run "The destination folder does not exist: $destinationFull. Create it first; the script never creates it."
    }
    if (Test-InsideOrEqual $destinationFull $repoRoot) {
        Stop-Run "The destination must be outside the repository ($repoRoot): $destinationFull. Backups hold financial data."
    }
    $script:DestinationPath = $destinationFull
    $script:LogFile = Join-Path $destinationFull $LogName

    # An interrupted run (Ctrl+C, a stopped task) leaves its .partial folder: report it, never delete it.
    $staleNames = @(Get-ChildItem -LiteralPath $destinationFull -Directory -Filter '*.partial' | ForEach-Object Name)
    foreach ($stale in @(Get-ChildItem -LiteralPath $destinationFull -Directory -Filter '*.partial')) {
        Write-Host "An unfinished backup from an interrupted run is in the destination: $($stale.Name). It is not a backup; delete it by hand." -ForegroundColor Yellow
    }

    $dump = Find-MongoTool 'mongodump'
    if (-not $dump) { Stop-Run (Get-ToolsMissingMessage 'mongodump') }
    $script:Mongosh = Find-Tool 'mongosh'
    if (-not $script:Mongosh) { Stop-Run 'mongosh was not found on PATH or in its default install locations; see docs/LOCAL-SETUP.md.' }

    $name = (Get-Date).ToString($FolderFormat, $Invariant)
    $finalPath = Join-Path $destinationFull $name
    $partialPath = Join-Path $destinationFull "$name.partial"
    if ((Test-Path -LiteralPath $finalPath) -or (Test-Path -LiteralPath $partialPath)) {
        Stop-Run "A backup named $name (or $name.partial) already exists in the destination. Nothing was written; try again in a minute."
    }

    $versionText = & $dump --version 2>&1 | Out-String
    $toolVersion = if ($versionText -match 'version:\s*(\S+)') { $Matches[1] } else { 'unknown' }

    Write-Step "Backing up database '$Database' from $script:SafeUri to $finalPath"
    $delays = @(2, 5)
    $consistent = $false
    $dumpOutput = ''
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $before = Get-LedgerState $Database
        if (-not $before) { Stop-Run "Could not read database '$Database' from $script:SafeUri with mongosh; is MongoDB running?" }
        if ($before.Collections -eq 0) { Stop-Run "Database '$Database' does not exist or has no collections; nothing to back up." }

        $script:PartialPath = $partialPath
        $dumpOutput = & $dump --uri $Uri --db $Database --out $partialPath 2>&1 | Out-String
        $dumpExit = $LASTEXITCODE
        if ($dumpExit -ne 0) {
            $tail = (($dumpOutput -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
            Stop-Run "mongodump failed (exit code $dumpExit): $(Get-SafeUri $tail)"
        }

        $after = Get-LedgerState $Database
        if (-not $after) { Stop-Run "Could not read database '$Database' from $script:SafeUri with mongosh after the dump." }
        if ($before.Heads -ceq $after.Heads) { $consistent = $true; break }

        Remove-Partial
        if ($attempt -lt 3) {
            Write-Host "The database changed during the dump (attempt $attempt of 3); trying again in $($delays[$attempt - 1]) s." -ForegroundColor Yellow
            Start-Sleep -Seconds $delays[$attempt - 1]
        }
    }
    if (-not $consistent) { Stop-Run 'The database kept changing during the backup (3 attempts); try again when it is quieter.' }

    $markerText = New-MarkerText $Database $name $toolVersion @($after.Records)
    Set-Content -LiteralPath (Join-Path $partialPath $MarkerName) -Value $markerText -NoNewline -Encoding utf8NoBOM
    Rename-Item -LiteralPath $partialPath -NewName $name
    $script:PartialPath = $null

    Write-Host "Backup written: $finalPath" -ForegroundColor Green
    foreach ($line in ($dumpOutput -split "`r?`n" | Where-Object { $_ -match 'done dumping' })) {
        Write-Host ("  " + ($line -replace '^.*done dumping\s*', ''))
    }

    # A retention failure keeps the finished backup but still ends with exit code 1, so a scheduled
    # task shows it before old backups fill the disk.
    $result = "ok $name"
    $retentionFailed = $false
    try {
        $deleted = @(Remove-OldBackups $Database $name)
        if ($deleted.Count -gt 0) { Write-Host "Deleted old backups (keeping the newest ${Keep}): $($deleted -join ', ')" }
    }
    catch {
        Write-Host "The backup is complete, but removing old backups failed: $($_.Exception.Message)" -ForegroundColor Red
        $result = "ok $name (retention failed: $($_.Exception.Message))"
        $retentionFailed = $true
    }
    if ($staleNames.Count -gt 0) { $result += " (unfinished from an interrupted run: $($staleNames -join ', '))" }
    Write-Log $result
    if ($retentionFailed) { exit 1 }
}

function Invoke-Restore {
    $backupFolder = Resolve-UserPath $Restore
    if (-not (Test-Path -LiteralPath $backupFolder -PathType Container)) { Stop-Run "The backup folder does not exist: $backupFolder" }

    $databaseFolders = @(Get-ChildItem -LiteralPath $backupFolder -Directory | Where-Object {
            @(Get-ChildItem -LiteralPath $_.FullName -File | Where-Object { $_.Name -like '*.bson' -or $_.Name -like '*.metadata.json' }).Count -gt 0
        })
    if ($databaseFolders.Count -ne 1) {
        Stop-Run "$backupFolder must contain exactly one database folder with .bson or .metadata.json files (found $($databaseFolders.Count))."
    }
    $source = $databaseFolders[0].Name
    Test-DatabaseName $source 'Database name in the backup'

    $marker = Get-MarkerOrNull $backupFolder
    $markerLocalName = $null
    if ($marker) {
        if (($marker.PSObject.Properties.Name -contains 'database') -and $marker.database -cne $source) {
            Stop-Run "The marker says database '$($marker.database)', but the backup folder holds '$source'. Not restoring."
        }
        if (($marker.PSObject.Properties.Name -contains 'localName') -and (Test-FolderName ([string] $marker.localName))) { $markerLocalName = [string] $marker.localName }
    }

    $backupTime = if ($markerLocalName) { $markerLocalName }
    elseif (Test-FolderName (Split-Path -Leaf $backupFolder)) { Split-Path -Leaf $backupFolder }
    else { (Get-Item -LiteralPath $backupFolder).LastWriteTime.ToString($FolderFormat, $Invariant) }

    $explicitTarget = $script:ExplicitTarget
    $target = if ($explicitTarget) { $TargetDatabase } else { "${source}_restored_$backupTime" }
    Test-DatabaseName $target 'Target database name'

    $restoreTool = Find-MongoTool 'mongorestore'
    if (-not $restoreTool) { Stop-Run (Get-ToolsMissingMessage 'mongorestore') }
    $script:Mongosh = Find-Tool 'mongosh'
    if (-not $script:Mongosh) { Stop-Run 'mongosh was not found on PATH or in its default install locations; see docs/LOCAL-SETUP.md.' }

    $existing = Get-CollectionCount $target
    if ($existing -gt 0) {
        if (-not $explicitTarget) {
            Stop-Run "The database '$target' already exists. Nothing changed. Pass -TargetDatabase to choose another name, or the same name to replace it."
        }
        if (Test-PortInUse $ApiPort) {
            Stop-Run "Something answers on 127.0.0.1:$ApiPort (the Api). Stop the app before replacing '$target'. Nothing changed."
        }
        # Typed at the keyboard only: piped or redirected input would act as a -Force, which this script has not.
        if ([Console]::IsInputRedirected -or ([Environment]::GetCommandLineArgs() | Where-Object { $_ -like '-NonI*' })) {
            Stop-Run "Replacing '$target' needs a confirmation typed in a console; a non-interactive run or redirected input cannot give it. Nothing changed."
        }

        Write-Host ''
        Write-Host "Target database : $target ($existing collections now)" -ForegroundColor Yellow
        Write-Host "Restored from   : $source, backup of $backupTime"
        Write-Host "The target database will be REPLACED completely: all its current data is dropped." -ForegroundColor Yellow
        Write-Host ''
        $answer = $null
        try { $answer = Read-Host "Type the target database name ($target) to continue" }
        catch { Stop-Run "No interactive console for the confirmation. Nothing changed." }
        if ($null -eq $answer) { Stop-Run 'No interactive console for the confirmation. Nothing changed.' }
        if ($answer -cne $target) {
            Write-Host 'Nothing changed.' -ForegroundColor Red
            exit 1
        }

        Write-Step "Dropping '$target'"
        $dropped = Invoke-MongoshJson "print(JSON.stringify(db.getSiblingDB('$target').dropDatabase()))"
        if (-not $dropped -or $dropped.ok -ne 1) { Stop-Run "Dropping '$target' failed; the restore did not run." }
    }

    Write-Step "Restoring '$source' into '$target' from $backupFolder"
    $arguments = @('--uri', $Uri, '--nsInclude', "$source.*")
    if ($source -cne $target) { $arguments += @('--nsFrom', "$source.*", '--nsTo', "$target.*") }
    $arguments += $backupFolder
    $output = & $restoreTool @arguments 2>&1 | Out-String
    $exit = $LASTEXITCODE
    if ($exit -ne 0) {
        $tail = (($output -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
        $state = if ($existing -gt 0) { "'$target' was dropped and is now empty or incomplete: do not start the app on it; run the same restore again." }
        else { "'$target' may hold part of the backup; drop it before trying again." }
        Stop-Run "mongorestore failed (exit code $exit): $(Get-SafeUri $tail) $state"
    }
    foreach ($line in ($output -split "`r?`n" | Where-Object { $_ -match 'documents? successfully restored|finished restoring' })) {
        Write-Host ("  " + ($line -replace '^\S+\s+', ''))
    }
    Write-Host "Restored into database '$target'." -ForegroundColor Green
}

try {
    if ($PSCmdlet.ParameterSetName -eq 'Restore') {
        Invoke-Restore
    }
    else {
        Invoke-Backup
    }
}
catch {
    Stop-Run $_.Exception.Message
}
exit 0
