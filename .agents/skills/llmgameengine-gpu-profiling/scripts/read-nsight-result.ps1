#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$TraceDirectory,
    [string]$TraceFile,
    [string]$ExportDirectory,
    [Nullable[int]]$CliExitCode = $null,
    [string]$CaptureLog
)
$ErrorActionPreference = 'Stop'

function Read-NsightKeyValues([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Missing export: $Path" }
    $values = [ordered]@{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $columns = $line -split "`t", 2
        if ($columns.Count -ne 2 -or [string]::IsNullOrWhiteSpace($columns[0])) { throw "Unsupported key/value export: $Path" }
        if ($values.Contains($columns[0])) { throw "Duplicate export key: $($columns[0])" }
        $values[$columns[0]] = $columns[1]
    }
    return ,$values
}

function Get-NsightDataRows([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    $lines = @(Get-Content -LiteralPath $Path | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    return [Math]::Max(0, $lines.Count - 1)
}

$traceRoot = (Resolve-Path -LiteralPath $TraceDirectory).Path
if (-not (Test-Path -LiteralPath $traceRoot -PathType Container)) { throw 'TraceDirectory must be a directory.' }
if (-not $TraceFile) {
    $traces = @(Get-ChildItem -LiteralPath $traceRoot -Filter '*.ngfx-gputrace' -File)
    if ($traces.Count -ne 1) { throw 'Choose exactly one trace with -TraceFile.' }
    $TraceFile = $traces[0].FullName
}
$traceItem = Get-Item -LiteralPath $TraceFile
if ($traceItem.PSIsContainer -or $traceItem.Extension -ine '.ngfx-gputrace' -or $traceItem.Length -eq 0) { throw 'Trace must be a nonempty .ngfx-gputrace file.' }

if (-not $ExportDirectory) {
    $candidates = @(@(Get-Item -LiteralPath $traceRoot) + @(Get-ChildItem -LiteralPath $traceRoot -Directory) | Where-Object {
        (Test-Path -LiteralPath (Join-Path $_.FullName 'REPRO_INFO.xls') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $_.FullName 'GPUTRACE_FRAME.xls') -PathType Leaf)
    })
    if ($candidates.Count -ne 1) { throw 'Choose exactly one export with -ExportDirectory.' }
    $ExportDirectory = $candidates[0].FullName
}
$exportRoot = (Resolve-Path -LiteralPath $ExportDirectory).Path
$metadata = Read-NsightKeyValues (Join-Path $exportRoot 'REPRO_INFO.xls')
$rawMetrics = Read-NsightKeyValues (Join-Path $exportRoot 'GPUTRACE_FRAME.xls')
if ($metadata.Count -eq 0 -or $rawMetrics.Count -eq 0) { throw 'Metadata and counters must be nonempty.' }
$metrics = [ordered]@{}
foreach ($key in $rawMetrics.Keys) {
    [double]$numeric = 0
    $isNumeric = [double]::TryParse($rawMetrics[$key], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$numeric)
    $metrics[$key] = if ($isNumeric -and [double]::IsFinite($numeric)) { $numeric } else { $rawMetrics[$key] }
}
$framePath = Join-Path $exportRoot 'FRAME.xls'
$frameAggregate = if (Test-Path -LiteralPath $framePath -PathType Leaf) { Read-NsightKeyValues $framePath } else { $null }
$warnings = @()
$notices = @()
if ($CaptureLog) {
    $logLines = @(Get-Content -LiteralPath $CaptureLog)
    $warnings = @($logLines | Where-Object { $_ -match '(?i)warning|samples merged|dropped samples|samples dropped|lost samples' })
    $notices = @($logLines | Where-Object { $_ -match '(?i)not supported|unsupported|is unavailable' })
}
$status = if ($null -eq $CliExitCode) { 'artifacts-present-exit-unverified' } elseif ($CliExitCode -eq 0) { 'captured' } else { 'cli-failed-with-artifacts' }
[ordered]@{
    schemaVersion = 1
    status = $status
    cliExitCode = $CliExitCode
    trace = @{ path = $traceItem.FullName; bytes = $traceItem.Length; sha256 = (Get-FileHash -LiteralPath $traceItem.FullName -Algorithm SHA256).Hash }
    exportDirectory = $exportRoot
    metadata = $metadata
    metricCount = $metrics.Count
    metrics = $metrics
    frameAggregate = $frameAggregate
    regimeDataRows = Get-NsightDataRows (Join-Path $exportRoot 'GPUTRACE_REGIMES.xls')
    eventDataRows = Get-NsightDataRows (Join-Path $exportRoot 'D3DPERF_EVENTS.xls')
    collectionWarnings = $warnings
    collectionNotices = $notices
    validationScope = 'Trace/export presence, format and supplied CLI exit only. Match target/run metadata and logs separately; normal application teardown and performance conclusions are unverified.'
} | ConvertTo-Json -Depth 8
