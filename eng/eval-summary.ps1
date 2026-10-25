#Requires -Version 7.0
[CmdletBinding()]
param([string]$ResultsRoot=(Join-Path $PSScriptRoot '../artifacts/llm-minigame-eval/runs'),[string]$OutputJson,[ValidateSet('All','Evaluation','NegativeControl','Calibration')][string]$Purpose='All')
$ErrorActionPreference='Stop'
$rows=@(Get-ChildItem -LiteralPath $ResultsRoot -Filter result.json -Recurse -File | ForEach-Object {
    $r=Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
    if($Purpose -ne 'All' -and $r.purpose -ne $Purpose){return}
    [pscustomobject]@{manifest=$r.manifestSha256;task=$r.taskId;purpose=$r.purpose;status=$r.status;seconds=[Math]::Round($r.elapsedSeconds,2)
        buildFailures=$r.buildFailures;checks=$r.checkerInvocations;files=$r.changedFiles;added=$r.linesAdded;removed=$r.linesRemoved
        human=$r.humanIntervention;tokens=$r.tokens;capture=$r.checks.capture;result=$_.FullName}
})
if($OutputJson){[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputJson),($rows|ConvertTo-Json -Depth 6)+"`n",[Text.UTF8Encoding]::new($false))}
$rows | Format-Table task,purpose,status,seconds,buildFailures,checks,files,added,removed,human,tokens -AutoSize
