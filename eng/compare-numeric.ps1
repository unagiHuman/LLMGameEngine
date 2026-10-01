#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$LeftReport,
    [Parameter(Mandatory)][string]$RightReport,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$comparisonRoot = Split-Path $PSScriptRoot -Parent
$comparisonOutput = [System.IO.Path]::GetFullPath($(if ([System.IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $comparisonRoot $OutputPath }))
if (-not $comparisonOutput.StartsWith($comparisonRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Comparison evidence must be inside the workspace.'
}
if (Test-Path -LiteralPath $comparisonOutput) { throw 'Use a new comparison evidence file.' }
$comparisonLeft = Get-Content -LiteralPath $LeftReport -Raw | ConvertFrom-Json
$comparisonRight = Get-Content -LiteralPath $RightReport -Raw | ConvertFrom-Json
$comparisonStatus = 'failed'
$comparisonFailure = $null
try {
    foreach ($comparisonProbe in @($comparisonLeft, $comparisonRight)) {
        if ($comparisonProbe.event -ne 'engine.numeric.probe' -or $comparisonProbe.status -ne 'passed' -or
            $comparisonProbe.failedCases -ne 0 -or $comparisonProbe.passedCases -le 0 -or
            $comparisonProbe.suiteVersion -ne 'w2-numeric-probe-v1') {
            throw 'Both reports must contain a successful W2 numeric probe.'
        }
        $comparisonBytes = [System.Text.Encoding]::UTF8.GetBytes($comparisonProbe.rawPayload)
        $comparisonHash = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($comparisonBytes)).ToLowerInvariant()
        if ($comparisonHash -ne $comparisonProbe.rawFingerprint) { throw 'A report fingerprint does not match its raw payload.' }
    }
    if ($comparisonLeft.contractId -ne $comparisonRight.contractId -or
        $comparisonLeft.fixtureSha256 -ne $comparisonRight.fixtureSha256 -or
        $comparisonLeft.passedCases -ne $comparisonRight.passedCases -or
        $comparisonLeft.rawFingerprint -ne $comparisonRight.rawFingerprint -or
        $comparisonLeft.rawPayload -cne $comparisonRight.rawPayload) {
        throw 'Numeric contracts, fixtures, checks or ordered raw payloads differ.'
    }
    $comparisonStatus = 'passed'
} catch {
    $comparisonFailure = $_.Exception.Message
} finally {
    New-Item -ItemType Directory -Path (Split-Path $comparisonOutput -Parent) -Force | Out-Null
    [ordered]@{
        schemaVersion = 1; task = 'W2-numeric-payload-comparison'
        generatedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        status = $comparisonStatus; failure = $comparisonFailure
        suiteVersion = $comparisonLeft.suiteVersion; contractId = $comparisonLeft.contractId
        fixtureSha256 = $comparisonLeft.fixtureSha256; rawFingerprint = $comparisonLeft.rawFingerprint
        passedCases = $comparisonLeft.passedCases
        left = [ordered]@{ report = $LeftReport; mode = $comparisonLeft.mode; architecture = $comparisonLeft.architecture; runtimeIdentifier = $comparisonLeft.runtimeIdentifier; runtimeVersion = $comparisonLeft.runtimeVersion }
        right = [ordered]@{ report = $RightReport; mode = $comparisonRight.mode; architecture = $comparisonRight.architecture; runtimeIdentifier = $comparisonRight.runtimeIdentifier; runtimeVersion = $comparisonRight.runtimeVersion }
        crossCpuComparison = ($comparisonLeft.architecture -ne $comparisonRight.architecture)
        scope = 'Equality of the supplied W2 fixture observations and motion raw payloads; not full engine or platform certification.'
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $comparisonOutput -Encoding utf8
}
if ($comparisonStatus -ne 'passed') { throw $comparisonFailure }
Write-Output ('Numeric payloads match. Report: ' + $comparisonOutput)
