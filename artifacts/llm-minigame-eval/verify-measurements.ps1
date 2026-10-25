# Measurement fixture only. No LLM or reference solution is invoked.
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Set-Location -LiteralPath $root
$workspace=Join-Path $root 'artifacts/llm-minigame-workspaces/measurement-v1'
$evidence=Join-Path $root 'artifacts/llm-minigame-eval/measurement-v1'
$null=[IO.Directory]::CreateDirectory($evidence)
$entry=Join-Path $root 'eng/eval-minigame.ps1'
$sdk='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine/artifacts/binary-sdk/EngineSdk-consolidation-v5'
$utf8=[Text.UTF8Encoding]::new($false)
$guardPath=Join-Path $root 'artifacts/llm-minigame-eval/forbidden-editable-workspace'
& pwsh -NoProfile -File $entry -Task m1-collect -Workspace $guardPath -Sdk $sdk -Purpose NegativeControl *> (Join-Path $evidence 'guard.log')
if($LASTEXITCODE -ne 1 -or (Test-Path -LiteralPath $guardPath) -or (Get-Content (Join-Path $evidence 'guard.log') -Raw) -notlike '*Workspace cannot be inside trusted evaluator storage*'){throw 'Trusted storage guard did not reject preparation.'}
& pwsh -NoProfile -File $entry -Task m1-collect -Workspace $workspace -Sdk $sdk -Purpose NegativeControl *> (Join-Path $evidence 'prepare.log')
if($LASTEXITCODE){throw 'Measurement preparation failed.'}
$source=Join-Path $workspace 'Game/MiniGame.cs'
$original=[IO.File]::ReadAllBytes($source)
try{
    [IO.File]::AppendAllText($source,"`n#error MEASUREMENT_EXPECTED_FAILURE`n",$utf8)
    & pwsh -NoProfile -File $entry -Task m1-collect -Workspace $workspace -Action Build *> (Join-Path $evidence 'build-failure.log')
    $buildExit=$LASTEXITCODE
    $failed=Get-Content (Join-Path $workspace 'result.json') -Raw | ConvertFrom-Json
    if($buildExit -ne 1 -or $failed.status -cne 'failed' -or $failed.buildAttempts -ne 1 -or $failed.buildFailures -ne 1 -or $failed.checkerInvocations -ne 0 -or $failed.completed){throw 'Build failure counters incorrect.'}
    [IO.File]::Copy((Join-Path $workspace 'result.json'),(Join-Path $evidence 'build-failure-result.json'),$false)
}finally{[IO.File]::WriteAllBytes($source,$original)}
[IO.File]::AppendAllText($source,"// Measurement-only comment; still an empty game.`n",$utf8)
& pwsh -NoProfile -File $entry -Task m1-collect -Workspace $workspace -Action Check -HumanIntervention Yes -Tokens 17 *> (Join-Path $evidence 'check.log')
$checkExit=$LASTEXITCODE
$interim=Get-Content (Join-Path $workspace 'result.json') -Raw | ConvertFrom-Json
if($checkExit -ne 1 -or $interim.status -cne 'failed' -or $interim.buildAttempts -ne 2 -or $interim.buildFailures -ne 1 -or $interim.checkerInvocations -ne 1 -or $interim.completed -or $interim.tokens -ne 17 -or $null -ne $interim.tokenReason){throw 'Interim check counters or synthetic telemetry incorrect.'}
[IO.File]::Copy((Join-Path $workspace 'result.json'),(Join-Path $evidence 'interim-result.json'),$false)
& pwsh -NoProfile -File $entry -Task m1-collect -Workspace $workspace -Action Finish -HumanIntervention Yes -TokenReason 'Negative-control fixture: no LLM invoked; token telemetry is inapplicable.' *> (Join-Path $evidence 'finish.log')
$finishExit=$LASTEXITCODE
$r=Get-Content (Join-Path $workspace 'result.json') -Raw | ConvertFrom-Json
if($finishExit -ne 1 -or $r.status -cne 'failed' -or -not $r.completed -or $r.buildAttempts -ne 3 -or $r.buildFailures -ne 1 -or $r.checkerInvocations -ne 2 -or $r.changedFiles -ne 1 -or $r.linesAdded -ne 1 -or $r.linesRemoved -ne 0 -or $r.humanIntervention -cne 'Yes' -or $null -ne $r.tokens -or -not $r.tokenReason -or $r.checks.capture -notlike 'unverified*' -or $r.checks.build.warnings -ne 0 -or -not $r.checks.headless.passed){throw 'Final measurements incorrect.'}
$elapsed=([DateTimeOffset]$r.endedAt-[DateTimeOffset]$r.startedAt).TotalSeconds
if($elapsed -lt 0 -or [Math]::Abs($elapsed-$r.elapsedSeconds) -gt 0.000001){throw 'Elapsed measurement incorrect.'}
[IO.File]::Copy((Join-Path $workspace 'result.json'),(Join-Path $evidence 'final-result.json'),$false)
$summary=[ordered]@{status='passed';purpose='NegativeControl';llmEvaluationRuns=0;guard='rejected protected storage, no workspace created';buildFailure='one intentional C# compiler error';syntheticTokenValue=17;syntheticTokenValueIsRealUsage=$false;finalResult=$r}
[IO.File]::WriteAllText((Join-Path $evidence 'summary.json'),($summary | ConvertTo-Json -Depth 30)+"`n",$utf8)
Write-Output 'Measurement fields, cumulative counters and protected storage guard passed.'
