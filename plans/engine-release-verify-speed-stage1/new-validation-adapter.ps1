#Requires -Version 7
param([Parameter(Mandatory)][string]$ProductDirectory)
$ErrorActionPreference='Stop'
$product=[IO.Path]::GetFullPath($ProductDirectory);$exe=Join-Path $product 'ReleaseVerify.exe';$sdk=$env:RV_SDK;$parent=$env:RV_EVIDENCE
if(-not [IO.File]::Exists($exe) -or -not $sdk -or -not $parent){throw 'RV_VALIDATION_INPUT'}
$run=Join-Path $parent ('new-validation-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($run)|Out-Null
function Check-Run([string]$name,[string[]]$parameters){Write-Host "RV_VALIDATION_START $name";& $exe @parameters;if($LASTEXITCODE -ne 0){throw "RV_VALIDATION_FAILED $name exit=$LASTEXITCODE"};Write-Host "RV_VALIDATION_END $name"}
Check-Run 'cpu' @((Join-Path $run 'verification.json'))
Check-Run 'host-save' @('--restart-state','-',(Join-Path $run 'save.json'))
Check-Run 'host-restore' @('--restart-state',(Join-Path $run 'save.json'),(Join-Path $run 'restored.json'))
$a=Get-Content -LiteralPath (Join-Path $run 'save.json') -Raw|ConvertFrom-Json;$b=Get-Content -LiteralPath (Join-Path $run 'restored.json') -Raw|ConvertFrom-Json
if($a.checkpoint -cne $b.checkpoint -or $a.yaw -ne $b.yaw -or $a.pitch -ne $b.pitch -or ($a.eye -join ',') -cne ($b.eye -join ',')){throw 'RV_VALIDATION_RESTART_STATE'}
Check-Run 'window' @('--window',(Join-Path $sdk 'shaders'),(Join-Path $run 'window'),'--self-test')
$window=Get-Content -LiteralPath (Join-Path $run 'window/window.json') -Raw|ConvertFrom-Json;if($window.status -cne 'passed' -or $window.presents -ne 180){throw 'RV_VALIDATION_WINDOW'}
