#Requires -Version 7.2
<#
.SYNOPSIS
    Proves that a backup made by backup-local.ps1 restores: the weekly check, also run by hand.

.DESCRIPTION
    Fills a throwaway database fintrack_e2e_backup_<time> with invented documents of every collection,
    backs it up with scripts/backup-local.ps1, restores it side by side into <name>_restored and
    compares both: the same collections (with their options), in each the same documents byte for byte
    (raw BSON, by _id) and the same index definitions.

    The documents are the ones the Api's integration tests write (the app's own code and indexes):
    the script runs them with FINTRACK_BACKUP_SEED_DATABASE (tests/FinTrack.Api.IntegrationTests/ApiFixture.cs).
    What no test writes yet (outbox messages, handled events, reference data) the script adds itself.
    It fails when an expected collection is missing or empty, and when there is one it does not know,
    so that the comparison cannot pass on nothing and a new collection is added here.

    Both databases and the temporary backup folder are removed at the end, also after a failure. Only
    databases that did not exist when the script started are dropped.

    Needs the .NET SDK, mongosh, the MongoDB Database Tools and a MongoDB replica set.

.PARAMETER Database
    Optional name of the database to fill. It must be fintrack_e2e_backup_<letters, digits, underscore>
    and it must not exist; every other name is refused before the server is touched.

.PARAMETER Uri
    Connection string of the server. Default: mongodb://localhost:27017/?replicaSet=rs0.

.PARAMETER ToolsDirectory
    Optional. Passed to backup-local.ps1: where mongodump and mongorestore are.

.PARAMETER ChangeRestored
    To try the check itself: changes the restored copy before the comparison, which then must fail.
    Document: one journal entry's schemaVersion becomes a 64-bit integer (the same value, other bytes).
    Index: one unique index is replaced by one with the same name and keys that is not unique.

.OUTPUTS
    What was compared. Exit code 0 only when everything was compared and is equal; 1 otherwise.

.EXAMPLE
    pwsh scripts/dev/test-backup.ps1

.EXAMPLE
    pwsh scripts/dev/test-backup.ps1 -ChangeRestored Document
#>
[CmdletBinding()]
param(
    [string] $Database = "fintrack_e2e_backup_$([DateTime]::UtcNow.ToString('yyyyMMdd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture))",

    [string] $Uri = 'mongodb://localhost:27017/?replicaSet=rs0',

    [string] $ToolsDirectory,

    [ValidateSet('Document', 'Index')]
    [string] $ChangeRestored
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The only names this script ever writes or drops. Checked first, before anything reaches the server.
if ($Database -cnotmatch '^fintrack_e2e_backup_[A-Za-z0-9_]{1,34}$') {
    Write-Host "Refused: '$Database' is not a fintrack_e2e_backup_* name. Nothing was touched." -ForegroundColor Red
    exit 1
}

Import-Module (Join-Path $PSScriptRoot '..' 'FinTrack.Tools.psm1') -Force

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..' '..'))
$restored = "${Database}_restored"
$work = Join-Path ([System.IO.Path]::GetTempPath()) "fintrack-test-backup-$([Guid]::NewGuid().ToString('N'))"

# Every collection of the app. The second list is what no integration test writes yet.
$expected = @(
    'accounts_accounts', 'accounts_journal', 'accounts_ledger_heads', 'accounts_outbox', 'accounts_processed_events',
    'budget_buckets', 'budget_journal', 'budget_ledger_heads', 'budget_outbox', 'budget_processed_events', 'budget_settings',
    'ref_fx_rate_ranges', 'ref_fx_rates')
$addedHere = @(
    'accounts_outbox', 'accounts_processed_events', 'budget_outbox', 'budget_processed_events', 'ref_fx_rate_ranges', 'ref_fx_rates')

# Every mongosh script takes its input from the environment, so no name is spliced into code.
$existsScript = @'
const names = db.adminCommand({ listDatabases: 1, nameOnly: true }).databases.map(x => x.name);
print(JSON.stringify({ existing: [process.env.FT_SOURCE, process.env.FT_RESTORED].filter(n => names.includes(n)) }));
'@

# Invented documents, with the BSON types the app stores: UUIDs, dates, decimals, 32- and 64-bit integers.
$addScript = @'
const d = db.getSiblingDB(process.env.FT_SOURCE);
const expected = process.env.FT_EXPECTED.split(',');
const present = d.getCollectionNames();
const missing = expected.filter(n => !present.includes(n));
// Only into a collection the app has made: one this script made would hide that it is gone, and would have no indexes.
for (const name of process.env.FT_ADDED.split(',').filter(n => present.includes(n))) {
    d.getCollection(name).insertMany([1, 2, 3].map(n => ({
        _id: UUID(), ownerId: UUID(), schemaVersion: Int32(1), recordedAt: new Date(Date.UTC(2030, 0, n)),
        handlerName: 'invented-handler', eventId: UUID(), dispatchedAt: n === 1 ? null : new Date(Date.UTC(2030, 1, n)),
        base: 'X' + n, from: '2030-01-0' + n, date: '2030-01-0' + n,
        rate: Decimal128(n + '.2500'), version: Long(n), payload: { text: 'invented ' + n, list: [n, n * 1.5, true, null] },
    })));
}
const empty = expected.filter(n => present.includes(n) && d.getCollection(n).countDocuments() === 0);
print(JSON.stringify({ missing, empty, unknown: present.filter(n => !expected.includes(n)) }));
'@

$changeScript = @'
const d = db.getSiblingDB(process.env.FT_RESTORED);
let done;
if (process.env.FT_CHANGE === 'Document') {
    const one = d.budget_journal.find().sort({ _id: 1 }).limit(1).next();
    done = d.budget_journal.updateOne({ _id: one._id }, { $set: { schemaVersion: Long(1) } }).modifiedCount === 1;
} else {
    d.budget_settings.dropIndex('ownerId_unique');
    d.budget_settings.createIndex({ ownerId: 1 }, { name: 'ownerId_unique' });
    done = true;
}
print(JSON.stringify({ done }));
'@

# Documents as the server stores them ({ raw: true } returns the BSON bytes), matched by the bytes of their _id.
$compareScript = @'
const sides = [db.getSiblingDB(process.env.FT_SOURCE), db.getSiblingDB(process.env.FT_RESTORED)];
const differences = [];
const compared = [];
const infos = sides.map(d => new Map(d.getCollectionInfos().map(i => [i.name, EJSON.stringify({ type: i.type, options: i.options }, { relaxed: false })])));
// Anything but bytes would turn into the same text for every document, and the comparison would pass on nothing.
const base64 = (name, item) => {
    if (Object.prototype.toString.call(item) !== '[object Uint8Array]') { throw new Error(name + ': a document was not read as raw bytes'); }
    return Buffer.from(item).toString('base64');
};
const raw = (d, name, projection) => d.getCollection(name).find({}, projection, { raw: true }).sort({ _id: 1 }).toArray().map(b => base64(name, b));
const documents = (d, name) => {
    const ids = raw(d, name, { _id: 1 });
    const whole = raw(d, name, {});
    if (ids.length !== whole.length) { throw new Error(name + ' changed while it was read'); }
    const byId = new Map(ids.map((id, i) => [id, whole[i]]));
    if (byId.size !== whole.length) { throw new Error(name + ': ' + whole.length + ' documents read, but only ' + byId.size + ' different _id values'); }
    return byId;
};
const indexes = (d, name) => new Map(d.getCollection(name).getIndexes().map(i => [i.name, EJSON.stringify(i, { relaxed: false })]));
const diff = (what, left, right) => {
    for (const [key, value] of left) {
        if (!right.has(key)) { differences.push(what + ' ' + key + ': missing in the restored copy'); }
        else if (right.get(key) !== value) { differences.push(what + ' ' + key + ': differs'); }
    }
    for (const key of right.keys()) {
        if (!left.has(key)) { differences.push(what + ' ' + key + ': only in the restored copy'); }
    }
};
diff('collection', infos[0], infos[1]);
for (const name of [...infos[0].keys()].filter(n => infos[1].has(n)).sort()) {
    const [left, right] = sides.map(d => documents(d, name));
    const [leftIndexes, rightIndexes] = sides.map(d => indexes(d, name));
    diff(name + ' document with _id (base64)', left, right);
    diff(name + ' index', leftIndexes, rightIndexes);
    compared.push({ name, documents: left.size, indexes: leftIndexes.size });
}
print(JSON.stringify({ differences, compared }));
'@

function Write-Step([string] $Text) { Write-Host "==> $Text" -ForegroundColor Cyan }

# Runs a mongosh script that prints one JSON line and returns it parsed.
function Invoke-Mongosh([string] $Script) {
    $file = Join-Path $work 'script.js'
    Set-Content -LiteralPath $file -Value $Script -Encoding utf8NoBOM
    $output = & $mongosh $Uri --quiet --norc $file 2>&1 | Out-String
    $exit = $LASTEXITCODE
    $json = $output -split "`r?`n" | Where-Object { $_.StartsWith('{') } | Select-Object -Last 1
    if ($exit -ne 0 -or -not $json) { throw "mongosh failed (exit code $exit): $(Get-SafeUri $output.Trim())" }
    return $json | ConvertFrom-Json
}

function Invoke-BackupScript([string[]] $Arguments) {
    if ($ToolsDirectory) { $Arguments += @('-ToolsDirectory', $ToolsDirectory) }
    & (Get-Process -Id $PID).Path -NoProfile -File (Join-Path $repoRoot 'scripts' 'backup-local.ps1') @Arguments -Uri $Uri
    if ($LASTEXITCODE -ne 0) { throw "backup-local.ps1 failed (exit code $LASTEXITCODE)." }
}

$mongosh = Find-Tool 'mongosh'
$dotnet = Find-Tool 'dotnet'
if (-not $mongosh -or -not $dotnet) {
    Write-Host 'mongosh and dotnet are needed; see docs/LOCAL-SETUP.md.' -ForegroundColor Red
    exit 1
}

$exitCode = 1
$ours = $false   # true once it is known that neither database exists, so what appears under these names is ours
$saved = @{}
$variables = 'FT_SOURCE', 'FT_RESTORED', 'FT_EXPECTED', 'FT_ADDED', 'FT_CHANGE', 'FINTRACK_TEST_MONGO', 'FINTRACK_BACKUP_SEED_DATABASE'
foreach ($name in $variables) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }

try {
    New-Item -ItemType Directory -Path $work | Out-Null
    $env:FT_SOURCE = $Database
    $env:FT_RESTORED = $restored
    $env:FT_EXPECTED = $expected -join ','
    $env:FT_ADDED = $addedHere -join ','

    $existing = @((Invoke-Mongosh $existsScript).existing)
    if ($existing.Count -gt 0) { throw "Refused: $($existing -join ', ') exists already. Nothing was changed." }
    $ours = $true

    Write-Step "Filling '$Database' through the Api's integration tests"
    $env:FINTRACK_TEST_MONGO = $Uri
    $env:FINTRACK_BACKUP_SEED_DATABASE = $Database
    Push-Location $repoRoot
    try {
        & $dotnet test --project tests/FinTrack.Api.IntegrationTests --configuration Release
        if ($LASTEXITCODE -ne 0) { throw "The Api's integration tests failed (exit code $LASTEXITCODE)." }
    }
    finally { Pop-Location }

    $filled = Invoke-Mongosh $addScript
    $problems = @(
        @($filled.missing) | ForEach-Object { "$_ is missing" }
        @($filled.empty) | ForEach-Object { "$_ is empty" }
        @($filled.unknown) | ForEach-Object { "$_ is not in this script's list of collections; add it" })
    if ($problems.Count -gt 0) { throw "The filled database is not complete: $($problems -join '; ')." }

    Write-Step "Backing up '$Database' and restoring it into '$restored'"
    $destination = Join-Path $work 'backups'
    New-Item -ItemType Directory -Path $destination | Out-Null
    Invoke-BackupScript @('-Destination', $destination, '-Database', $Database)
    $folders = @(Get-ChildItem -LiteralPath $destination -Directory)
    if ($folders.Count -ne 1) { throw "Expected one backup folder, found $($folders.Count)." }
    Invoke-BackupScript @('-Restore', $folders[0].FullName, '-TargetDatabase', $restored)

    if ($ChangeRestored) {
        Write-Step "Changing one $($ChangeRestored.ToLowerInvariant()) of the restored copy"
        $env:FT_CHANGE = $ChangeRestored
        if (-not (Invoke-Mongosh $changeScript).done) { throw 'The restored copy was not changed.' }
    }

    Write-Step 'Comparing'
    $result = Invoke-Mongosh $compareScript
    $compared = @($result.compared)
    $compared | ForEach-Object { Write-Host ('  {0,-28} {1,5} documents {2,2} indexes' -f $_.name, $_.documents, $_.indexes) }
    $totals = '{0} collections, {1} documents, {2} indexes' -f $compared.Count,
        ($compared | Measure-Object -Property documents -Sum).Sum, ($compared | Measure-Object -Property indexes -Sum).Sum

    $differences = @($result.differences)
    $uncompared = @($expected | Where-Object { $name = $_; -not ($compared | Where-Object { $_.name -ceq $name -and $_.documents -gt 0 }) })
    if ($differences.Count -gt 0) {
        $differences | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
        Write-Host "FAILED: $($differences.Count) difference(s); compared $totals." -ForegroundColor Red
    }
    elseif ($uncompared.Count -gt 0) {
        Write-Host "FAILED: not compared, or empty: $($uncompared -join ', ')." -ForegroundColor Red
    }
    else {
        Write-Host "Equal: $totals compared." -ForegroundColor Green
        $exitCode = 0
    }
}
catch {
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    if ($ours) {
        try {
            # The two names were checked above; only these are ever dropped.
            Invoke-Mongosh @'
for (const name of [process.env.FT_SOURCE, process.env.FT_RESTORED]) { db.getSiblingDB(name).dropDatabase(); }
print(JSON.stringify({ dropped: true }));
'@ | Out-Null
            Write-Host "Dropped '$Database' and '$restored'."
        }
        catch {
            Write-Host "Could not drop '$Database' and '$restored'; drop them by hand: $($_.Exception.Message)" -ForegroundColor Red
            $exitCode = 1
        }
    }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    foreach ($name in $variables) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}
exit $exitCode
