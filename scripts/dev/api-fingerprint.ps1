#Requires -Version 7.4
<#
.SYNOPSIS
    Records the answers of a running FinTrack Api's read routes into one canonical JSON file, or compares two such files.

.DESCRIPTION
    The cross-version proof of the accounts-from-budget migration (plan 2 C23 (2)): fingerprint the Api of the build before the
    extraction on a stage 2a database, migrate, fingerprint the Api of the new build on the same database, and compare. The answers
    must be equal.

    RECORD (-Out <file>)
    Reads, with GET, from the Api at -BaseUrl:
      - /api/v1/settings, /api/v1/overview, /api/v1/buckets?includeArchived=true, /api/v1/loans?includeClosed=true,
        /api/v1/accounts?includeArchived=true, /api/v1/plans?includeEnded=true and /api/v1/plans/{id} for every plan listed;
      - the journal (/api/v1/journal?limit=200, every page), kept as one list in the Api's order, without the entries of type
        BalanceObserved and without the reversals of them (the old build returns observations in Budget's journal; the new build
        keeps them in the Accounts context). Page cursors are not recorded;
      - /api/v1/reconciliation (today) and /api/v1/reconciliation?asOf=<day> for every day that has an observation;
      - /api/v1/reports/monthly?month=<m> for every month from the first journal entry's month to today's month (in the owner's
        time zone from the settings).
    Each answer is recorded as its HTTP status and its JSON body; a problem answer is recorded the same way, so both builds must fail
    alike. Objects are written with their keys sorted (ordinal), arrays in the Api's order, values exactly as the Api wrote them
    (amounts stay strings, dates stay text). The file is UTF-8 without a BOM, LF line endings.

    The observation days and the first month are recorded under "inputs". The "before" run (old build) derives them from the old
    journal's observations (reversed ones included) and its first entry. The "after" run gives the "before" file with -Days and takes
    them from there, because the new journal has no observations any more.

    Rates must be offline for both runs, so both convert the same way: start each Api with an unreachable rate source (for example
    $env:FxRates__BaseAddress = 'http://127.0.0.1:9/' and $env:FxRates__Timeout = '00:00:02', skill e2e-run). The script itself never
    calls a rate source and never writes to the Api.

    COMPARE (-Compare <a> <b> [-IgnoreAdded])
    Compares two files written by -Out. Prints "equal" and exits 0, or prints up to 20 differing paths and exits 1. Exit code 2 when a
    file is missing or is not JSON.

    With -IgnoreAdded, for a newer build whose answers have new fields, an object property that exists only in the second file is not a
    difference: such properties are counted, not listed, and the count is printed with either result. An added object counts once,
    whatever it holds. A whole route that only the second file has is counted too, and named. Everything else stays a difference: a
    property only in the first file, a changed value, null on one side, a different array length.

.PARAMETER Out
    Record mode. The file to write (replaced when it exists).

.PARAMETER Days
    Record mode, optional. A file written earlier by -Out (the "before" run): its observation days and first month are used instead
    of those derived from the journal.

.PARAMETER BaseUrl
    Record mode. The Api's address without the route prefix. Default: http://localhost:7071.

.PARAMETER Compare
    Compare mode. The first file.

.PARAMETER Other
    Compare mode. The second file (the second positional value after -Compare).

.PARAMETER IgnoreAdded
    Compare mode, optional. Counts the properties that exist only in the second file instead of reporting them as differences.

.EXAMPLE
    # Before: the old build's Api runs on the database (offline rates).
    pwsh scripts/dev/api-fingerprint.ps1 -Out $env:TEMP\before.json

.EXAMPLE
    # After the migration: the new build's Api runs on the same database (offline rates).
    pwsh scripts/dev/api-fingerprint.ps1 -Out $env:TEMP\after.json -Days $env:TEMP\before.json
    pwsh scripts/dev/api-fingerprint.ps1 -Compare $env:TEMP\before.json $env:TEMP\after.json

.EXAMPLE
    # After an upgrade that only adds fields to the answers.
    pwsh scripts/dev/api-fingerprint.ps1 -Compare $env:TEMP\old.json $env:TEMP\new.json -IgnoreAdded
#>
[CmdletBinding(DefaultParameterSetName = 'Record')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Record')]
    [string] $Out,

    [Parameter(ParameterSetName = 'Record')]
    [string] $Days,

    [Parameter(ParameterSetName = 'Record')]
    [string] $BaseUrl = 'http://localhost:7071',

    [Parameter(Mandatory, ParameterSetName = 'Compare', Position = 0)]
    [string] $Compare,

    [Parameter(Mandatory, ParameterSetName = 'Compare', Position = 1)]
    [string] $Other,

    [Parameter(ParameterSetName = 'Compare')]
    [switch] $IgnoreAdded
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$FormatVersion = 1
$JournalPageSize = 200
$MaxDifferences = 20

# --- JSON helpers (System.Text.Json, so values keep the Api's exact text) -------------------------------------------------------

function ConvertFrom-JsonText([string] $Text) {
    return , [System.Text.Json.Nodes.JsonNode]::Parse($Text, $null, [System.Text.Json.JsonDocumentOptions]::new())
}

# A copy of the node with every object's keys in ordinal order; arrays keep their order; values are copied as they are.
function ConvertTo-CanonicalNode($Node) {
    if ($null -eq $Node) { return $null }
    if ($Node -is [System.Text.Json.Nodes.JsonObject]) {
        $sorted = [System.Text.Json.Nodes.JsonObject]::new()
        $keys = [string[]] @($Node | ForEach-Object { $_.Key })
        [Array]::Sort($keys, [StringComparer]::Ordinal)
        foreach ($key in $keys) { $sorted.Add($key, (ConvertTo-CanonicalNode $Node[$key])) }
        return , $sorted
    }
    if ($Node -is [System.Text.Json.Nodes.JsonArray]) {
        $array = [System.Text.Json.Nodes.JsonArray]::new()
        foreach ($item in $Node) { $array.Add((ConvertTo-CanonicalNode $item)) }
        return , $array
    }
    return , $Node.DeepClone()
}

function ConvertTo-JsonText($Node) {
    $stream = [System.IO.MemoryStream]::new()
    $options = [System.Text.Json.JsonWriterOptions]::new()
    $options.Indented = $true
    # Names stay readable in a diff; the file is never embedded in HTML.
    $options.Encoder = [System.Text.Encodings.Web.JavaScriptEncoder]::UnsafeRelaxedJsonEscaping
    $writer = [System.Text.Json.Utf8JsonWriter]::new($stream, $options)
    try {
        $Node.WriteTo($writer, $null)
        $writer.Flush()
        return ([System.Text.Encoding]::UTF8.GetString($stream.ToArray()) -replace "`r`n", "`n") + "`n"
    }
    finally {
        $writer.Dispose()
        $stream.Dispose()
    }
}

function Get-Text($Node, [string] $Name) {
    if ($null -eq $Node -or $Node -isnot [System.Text.Json.Nodes.JsonObject]) { return $null }
    $value = $Node[$Name]
    if ($null -eq $value) { return $null }
    return $value.ToString()
}

function Read-JsonFile([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "The file does not exist: $Path" }
    return , (ConvertFrom-JsonText (Get-Content -LiteralPath $Path -Raw -Encoding utf8))
}

# --- Record ----------------------------------------------------------------------------------------------------------------------

$script:Client = $null
$script:Routes = [System.Text.Json.Nodes.JsonObject]::new()

# GET <route>: the status and the parsed body (null when empty). A body that is not JSON is kept as text.
function Invoke-Get([string] $Route) {
    $response = $script:Client.GetAsync($BaseUrl.TrimEnd('/') + $Route).GetAwaiter().GetResult()
    try {
        $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $body = $null
        if ($text.Trim()) {
            try { $body = ConvertFrom-JsonText $text }
            catch { $body = [System.Text.Json.Nodes.JsonValue]::Create([string] $text) }
        }
        return [pscustomobject] @{ Status = [int] $response.StatusCode; Body = $body }
    }
    finally {
        $response.Dispose()
    }
}

# GET <route> and record its answer under the route.
function Add-Route([string] $Route) {
    $answer = Invoke-Get $Route
    $entry = [System.Text.Json.Nodes.JsonObject]::new()
    $entry.Add('status', [System.Text.Json.Nodes.JsonValue]::Create([int] $answer.Status))
    $entry.Add('body', $answer.Body)
    $script:Routes.Add("GET $Route", $entry)
    return $answer
}

# Every journal entry, all pages, in the Api's order (newest first).
function Get-Journal {
    $entries = [System.Collections.Generic.List[object]]::new()
    $cursor = $null
    $pages = 0
    do {
        $route = "/api/v1/journal?limit=$JournalPageSize"
        if ($cursor) { $route += '&cursor=' + [Uri]::EscapeDataString($cursor) }
        $answer = Invoke-Get $route
        if ($answer.Status -ne 200) { throw "GET $route answered $($answer.Status); the journal must be readable." }
        foreach ($entry in $answer.Body['entries']) { $entries.Add($entry) }
        $cursor = Get-Text $answer.Body 'nextCursor'
        $pages++
        if ($pages -gt 100000) { throw 'The journal did not end after 100000 pages.' }
    } while ($cursor)
    return , $entries
}

function Get-Today($Settings) {
    $utcNow = [DateTimeOffset]::UtcNow
    $zone = Get-Text $Settings 'timeZone'
    if ($zone) {
        try { return [DateOnly]::FromDateTime([TimeZoneInfo]::ConvertTime($utcNow, [TimeZoneInfo]::FindSystemTimeZoneById($zone)).DateTime) }
        catch { Write-Host "The time zone '$zone' is unknown here; today is taken in UTC." -ForegroundColor Yellow }
    }
    return [DateOnly]::FromDateTime($utcNow.UtcDateTime)
}

function Invoke-Record {
    $script:Client = [System.Net.Http.HttpClient]::new()
    $script:Client.Timeout = [TimeSpan]::FromSeconds(60)
    try {
        try { $health = Invoke-Get '/api/v1/health' }
        catch { throw "The Api does not answer at $($BaseUrl): $($_.Exception.Message)" }
        if ($health.Status -ne 200) { throw "GET /api/v1/health answered $($health.Status)." }

        $settings = Add-Route '/api/v1/settings'
        if ($settings.Status -ne 200) { throw "GET /api/v1/settings answered $($settings.Status); the owner has no settings." }
        [void] (Add-Route '/api/v1/overview')
        [void] (Add-Route '/api/v1/buckets?includeArchived=true')
        [void] (Add-Route '/api/v1/loans?includeClosed=true')
        [void] (Add-Route '/api/v1/accounts?includeArchived=true')
        $plans = Add-Route '/api/v1/plans?includeEnded=true'
        if ($plans.Status -eq 200) {
            foreach ($plan in $plans.Body) { [void] (Add-Route "/api/v1/plans/$(Get-Text $plan 'id')") }
        }

        # The journal without observations and their reversals.
        $all = Get-Journal
        $observations = @($all | Where-Object { (Get-Text $_ 'type') -ceq 'BalanceObserved' })
        $observationIds = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($observation in $observations) { [void] $observationIds.Add((Get-Text $observation 'id')) }
        $journal = [System.Text.Json.Nodes.JsonArray]::new()
        $left = 0
        foreach ($entry in $all) {
            $type = Get-Text $entry 'type'
            if ($type -ceq 'BalanceObserved') { $left++; continue }
            if ($type -ceq 'Reversal' -and $observationIds.Contains([string] (Get-Text $entry 'reversedEntryId'))) { $left++; continue }
            $journal.Add($entry.DeepClone())
        }
        $journalEntry = [System.Text.Json.Nodes.JsonObject]::new()
        $journalEntry.Add('status', [System.Text.Json.Nodes.JsonValue]::Create(200))
        $journalEntry.Add('body', $journal)
        $script:Routes.Add('GET /api/v1/journal (all pages, without observations and their reversals)', $journalEntry)

        # The inputs: the observation days and the first month, from the -Days file or from this journal.
        if ($Days) {
            $previous = Read-JsonFile $Days
            $inputs = $previous['inputs']
            if ($null -eq $inputs) { throw "$Days has no inputs; give a file written by -Out." }
            $observationDays = [string[]] @($inputs['observationDays'] | ForEach-Object { $_.ToString() })
            $firstMonth = Get-Text $inputs 'firstMonth'
        }
        else {
            $observationDays = [string[]] @($observations | ForEach-Object { Get-Text $_ 'occurredOn' } | Sort-Object -Unique -CaseSensitive)
            $firstMonth = $null
            if ($all.Count -gt 0) {
                $first = [string[]] @($all | ForEach-Object { Get-Text $_ 'occurredOn' })
                [Array]::Sort($first, [StringComparer]::Ordinal)
                $firstMonth = $first[0].Substring(0, 7)
            }
        }
        [Array]::Sort($observationDays, [StringComparer]::Ordinal)

        [void] (Add-Route '/api/v1/reconciliation')
        foreach ($day in $observationDays) { [void] (Add-Route "/api/v1/reconciliation?asOf=$day") }

        $today = Get-Today $settings.Body
        $months = 0
        if ($firstMonth) {
            $month = [DateOnly]::ParseExact("$firstMonth-01", 'yyyy-MM-dd', [System.Globalization.CultureInfo]::InvariantCulture)
            $last = [DateOnly]::new($today.Year, $today.Month, 1)
            while ($month -le $last) {
                [void] (Add-Route "/api/v1/reports/monthly?month=$($month.ToString('yyyy-MM', [System.Globalization.CultureInfo]::InvariantCulture))")
                $month = $month.AddMonths(1)
                $months++
            }
        }

        $inputsNode = [System.Text.Json.Nodes.JsonObject]::new()
        $daysNode = [System.Text.Json.Nodes.JsonArray]::new()
        foreach ($day in $observationDays) { $daysNode.Add([System.Text.Json.Nodes.JsonValue]::Create([string] $day)) }
        $inputsNode.Add('observationDays', $daysNode)
        $inputsNode.Add('firstMonth', $(if ($firstMonth) { [System.Text.Json.Nodes.JsonValue]::Create([string] $firstMonth) } else { $null }))
        $inputsNode.Add('today', [System.Text.Json.Nodes.JsonValue]::Create($today.ToString('yyyy-MM-dd', [System.Globalization.CultureInfo]::InvariantCulture)))

        $root = [System.Text.Json.Nodes.JsonObject]::new()
        $root.Add('format', [System.Text.Json.Nodes.JsonValue]::Create($FormatVersion))
        $root.Add('inputs', $inputsNode)
        $root.Add('routes', $script:Routes)

        $text = ConvertTo-JsonText (ConvertTo-CanonicalNode $root)
        $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
        [System.IO.File]::WriteAllText($path, $text, [System.Text.UTF8Encoding]::new($false))

        Write-Host "Written: $path" -ForegroundColor Green
        Write-Host "  routes $($script:Routes.Count); journal entries $($journal.Count) (left out: $left observations and their reversals); observation days $($observationDays.Count); months $months"
    }
    finally {
        $script:Client.Dispose()
    }
}

# --- Compare ---------------------------------------------------------------------------------------------------------------------

$script:AddedCount = 0
$script:AddedRoutes = [System.Collections.Generic.List[string]]::new()

# Without -IgnoreAdded the walk stops at the limit. With it, the walk goes on to the end, so that the count of added properties is
# complete; only the list that is printed is cut.
function Test-Stop([System.Collections.Generic.List[string]] $Differences) {
    return -not $IgnoreAdded -and $Differences.Count -ge $MaxDifferences
}

function Compare-Node($Left, $Right, [string] $Path, [System.Collections.Generic.List[string]] $Differences) {
    if (Test-Stop $Differences) { return }
    if ($null -eq $Left -or $null -eq $Right) {
        if (-not ($null -eq $Left -and $null -eq $Right)) { $Differences.Add("$Path (null on one side)") }
        return
    }
    if ($Left -is [System.Text.Json.Nodes.JsonObject] -and $Right -is [System.Text.Json.Nodes.JsonObject]) {
        $keys = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
        foreach ($pair in $Left) { [void] $keys.Add($pair.Key) }
        foreach ($pair in $Right) { [void] $keys.Add($pair.Key) }
        foreach ($key in $keys) {
            if (-not $Left.ContainsKey($key)) {
                if (-not $IgnoreAdded) { $Differences.Add("$Path.$key (only in the second file)"); continue }
                $script:AddedCount++
                if ($Path -ceq '$.routes') { $script:AddedRoutes.Add($key) }
                continue
            }
            if (-not $Right.ContainsKey($key)) { $Differences.Add("$Path.$key (only in the first file)"); continue }
            Compare-Node $Left[$key] $Right[$key] "$Path.$key" $Differences
            if (Test-Stop $Differences) { return }
        }
        return
    }
    if ($Left -is [System.Text.Json.Nodes.JsonArray] -and $Right -is [System.Text.Json.Nodes.JsonArray]) {
        $count = [Math]::Min($Left.Count, $Right.Count)
        for ($index = 0; $index -lt $count; $index++) {
            Compare-Node $Left[$index] $Right[$index] "$Path[$index]" $Differences
            if (Test-Stop $Differences) { return }
        }
        if ($Left.Count -ne $Right.Count) { $Differences.Add("$Path (length $($Left.Count) and $($Right.Count))") }
        return
    }
    if ($Left.GetType() -ne $Right.GetType() -or $Left.ToJsonString() -cne $Right.ToJsonString()) {
        $Differences.Add($Path)
    }
}

function Invoke-Compare {
    try {
        $left = Read-JsonFile $Compare
        $right = Read-JsonFile $Other
    }
    catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
        exit 2
    }

    $differences = [System.Collections.Generic.List[string]]::new()
    Compare-Node $left $right '$' $differences
    $added = "added properties, only in the second file, not listed: $($script:AddedCount)"
    if ($differences.Count -eq 0) {
        if ($IgnoreAdded) {
            Write-Host "equal ($added)" -ForegroundColor Green
            Write-AddedRoutes
        }
        else {
            Write-Host 'equal' -ForegroundColor Green
        }
        exit 0
    }

    Write-Host "not equal; the first differing paths (at most $MaxDifferences):" -ForegroundColor Red
    $listed = if ($IgnoreAdded) { $differences | Select-Object -First $MaxDifferences } else { $differences }
    foreach ($difference in $listed) { Write-Host "  $difference" }
    if ($IgnoreAdded) {
        Write-Host $added
        Write-AddedRoutes
    }
    exit 1
}

# A whole added route is more than a new field, so it is named (a route holds no amounts).
function Write-AddedRoutes {
    foreach ($route in $script:AddedRoutes) { Write-Host "  added route: $route" -ForegroundColor Yellow }
}

if ($PSCmdlet.ParameterSetName -eq 'Compare') {
    Invoke-Compare
}

try {
    Invoke-Record
}
catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
exit 0
