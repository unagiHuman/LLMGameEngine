#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidateSet('show','pause','play','seek','bookmark-save','bookmark-restore','camera-authored','camera-free','capture','compare')][string]$Command,
    [string]$Name,
    [string]$Other,
    [float]$Time,
    [float]$StartTime = 0,
    [float]$StepSeconds = 0.016666667,
    [int]$WarmupFrames = 60,
    [long]$ExpectedRevision = 0,
    [ValidateRange(1,120)][int]$TimeoutSeconds = 30
)
$ErrorActionPreference = 'Stop'
$sessionRoot = [IO.Path]::GetFullPath($OutputDirectory)
function Read-SessionJson([string]$Path) {
    $sessionStream = [IO.FileStream]::new($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try { $sessionReader = [IO.StreamReader]::new($sessionStream); return $sessionReader.ReadToEnd() | ConvertFrom-Json }
    finally { if ($sessionReader) { $sessionReader.Dispose() }; $sessionStream.Dispose() }
}
$sessionReport = Read-SessionJson (Join-Path $sessionRoot 'live.json')
if ($sessionReport.status -ne 'running') { throw 'The Live session must be running.' }
if ($Command -eq 'show') {
    $sessionShow = Join-Path $sessionRoot 'session-ui.show.request'
    $sessionShowPending = Join-Path $sessionRoot ('session-show-' + [Guid]::NewGuid().ToString('N') + '.pending')
    [IO.File]::WriteAllText($sessionShowPending,'show')
    try {[IO.File]::Move($sessionShowPending,$sessionShow,$false)}
    finally {if(Test-Path -LiteralPath $sessionShowPending){Remove-Item -LiteralPath $sessionShowPending}}
    $sessionShowWatch = [Diagnostics.Stopwatch]::StartNew()
    while ($sessionShowWatch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $sessionShowState = Read-SessionJson (Join-Path $sessionRoot 'live.json')
        if ($sessionShowState.window.sessionWindow.visible) { @{status='shown';revision=$sessionShowState.revision} | ConvertTo-Json -Compress; exit 0 }
        if ($sessionShowState.status -ne 'running') { throw 'The Live session stopped before showing the comparison window.' }
        Start-Sleep -Milliseconds 100
    }
    throw 'Comparison window request timed out; inspect live.json before retrying.'
}
if ($ExpectedRevision -eq 0) { $ExpectedRevision = $sessionReport.revision }
$sessionId = [Guid]::NewGuid().ToString('N')
$sessionRequest = @{ id=$sessionId; expectedRevision=$ExpectedRevision; command=$Command; startTime=$StartTime; stepSeconds=$StepSeconds; warmupFrames=$WarmupFrames }
if ($Name) { $sessionRequest.name=$Name }
if ($Other) { $sessionRequest.other=$Other }
if ($PSBoundParameters.ContainsKey('Time')) { $sessionRequest.time=$Time }
$sessionPath = Join-Path $sessionRoot 'session.request.json'
if (Test-Path -LiteralPath $sessionPath) { throw 'Another session command is pending.' }
$sessionPending = Join-Path $sessionRoot ('session-' + $sessionId + '.pending')
[IO.File]::WriteAllText($sessionPending,($sessionRequest | ConvertTo-Json -Compress))
[IO.File]::Move($sessionPending,$sessionPath,$false)
$sessionReply = Join-Path $sessionRoot ('session/' + $sessionId + '.reply.json')
$sessionWatch = [Diagnostics.Stopwatch]::StartNew()
while ($sessionWatch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
    if (Test-Path -LiteralPath $sessionReply) {
        $sessionResult = Read-SessionJson $sessionReply
        if ($sessionResult.status -eq 'rejected') { throw $sessionResult.code }
        if ($Command -ne 'capture' -or $sessionResult.status -eq 'completed') { $sessionResult | ConvertTo-Json -Compress; exit 0 }
    }
    Start-Sleep -Milliseconds 100
}
throw 'Session command timed out; inspect its reply before retrying.'
