#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$GameDirectory,
      [string]$Publication="$($HOME.Replace('\','/'))/UnityProj/LLMGameEngine/artifacts/engine-sdk/current.json",
      [string]$ComparisonSdk="$($HOME.Replace('\','/'))/UnityProj/LLMGameEngine/artifacts/engine-sdk/builds/20261025-124012-1292d4c/EngineSdk")
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$output=[IO.Path]::GetFullPath($OutputDirectory)
$game=[IO.Path]::GetFullPath($GameDirectory)
if((Test-Path $output) -or (Test-Path $game)){throw 'Use new output and game directories.'}
New-Item -ItemType Directory $output -Force|Out-Null
$published=Get-Content $Publication -Raw|ConvertFrom-Json
$sdk=$published.sdk
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'
. "$PSScriptRoot/eval-run-process.ps1"
$summary=[ordered]@{status='running';publication=$published;game=$game;harnessVersion=(Get-Content "$root/eval/minigames/manifest.json" -Raw|ConvertFrom-Json).version}
Write-ManagedJson "$output/checks.json" $summary
function Run([string]$Name,[string[]]$Arguments,[int]$Timeout=600){
 $result=Invoke-ManagedProcess 'pwsh' (@('-NoProfile','-File')+$Arguments) $root "$output/$Name.log" $Timeout
 if($result.exitCode){throw ($Name+' failed: '+$result.exitCode+'; '+$result.log)}
 return $result
}
try{
 $summary.generate=Run 'generate' @("$sdk/new-game.ps1",'-Template','scene-window','-Name','BurdenV4Smoke','-OutputDirectory',$game,'-Dotnet',$dotnet)
 $first=Get-Content "$game/README.md" -First 1
 if($first -notmatch '^\[Start here: QUICKSTART\]'){throw 'Generated README entrance mismatch'}
 $summary.quickstartBytes=(Get-Item "$sdk/QUICKSTART.md").Length
 $summary.gettingStartedBytes=(Get-Item "$sdk/docs/getting-started.md").Length
 if($summary.quickstartBytes -gt 6144 -or $summary.gettingStartedBytes -gt 16558){throw 'Documentation byte budget exceeded'}
 $summary.api=Run 'api-discovery' @("$PSScriptRoot/verify-burden-sdk-discovery.ps1",'-SdkRoot',$sdk,'-Game',$game,'-OutputDirectory',"$output/discovery",'-ComparisonSdk',$ComparisonSdk)
 $product=Join-Path (Split-Path $game -Parent) ('.build/BurdenV4Smoke-'+[guid]::NewGuid().ToString('N'))
 $summary.build=Run 'build' @("$sdk/build-game.ps1",'-Project',$game,'-Runtime','CoreCLR','-OutputDirectory',$product,'-Dotnet',$dotnet)
 $summary.smoke=Run 'smoke' @("$sdk/run-game.ps1",'-Project',$game,'-ProductDirectory',$product,'-OutputDirectory',"$output/smoke",'-Dotnet',$dotnet,'-Smoke','-Frames','12','-Keys','0:space;1:-')
 $smoke=Get-Content "$output/smoke.run.json" -Raw|ConvertFrom-Json
 $gpu=Get-Content "$output/smoke/window.json" -Raw|ConvertFrom-Json
 if($smoke.status -cne 'passed' -or $smoke.reachedFrames -ne 12 -or $gpu.frames -ne 12 -or
    $gpu.rendererCreated -ne $gpu.rendererDestroyed -or $gpu.presenterCreated -ne $gpu.presenterDestroyed -or
    $gpu.consumerHandlesOpened -ne $gpu.consumerHandlesClosed){throw 'GPU smoke frame/resource mismatch'}
 $summary.smokeReceipt=$smoke;$summary.gpu=$gpu
 @{schemaVersion=1;events=@(@{atMs=0;kind='key';key='space';down=$true},@{atMs=80;kind='key';key='space';down=$false},
   @{atMs=120;kind='pointerDown';button='left';x=40;y=40},@{atMs=140;kind='pointerUp';button='left';x=40;y=40})}|ConvertTo-Json -Depth 8|Set-Content "$output/input.json"
 $summary.script=Run 'script' @("$sdk/run-game.ps1",'-Project',$game,'-ProductDirectory',$product,'-OutputDirectory',"$output/script",'-Dotnet',$dotnet,'-Script',"$output/input.json",'-Frames','6')
 $script=Get-Content "$output/script.run.json" -Raw|ConvertFrom-Json
 $gpuScript=Get-Content "$output/script/window.json" -Raw|ConvertFrom-Json
 if($script.status -cne 'passed' -or $script.inspection.frames -ne 6 -or $script.inspection.inspect.score -lt 1 -or
    $script.inputScript.events.Count -ne 4 -or $gpuScript.rendererCreated -ne $gpuScript.rendererDestroyed -or
    $gpuScript.presenterCreated -ne $gpuScript.presenterDestroyed){throw 'Script inspection/input/resource mismatch'}
 $summary.scriptReceipt=$script;$summary.scriptGpu=$gpuScript
 # One existing empty-game negative control checks formal stage/hash recording, never a reference answer.
 $workspace=Join-Path $root ('artifacts/v4-negative-'+[guid]::NewGuid().ToString('N').Substring(0,8))
 $summary.formalPrepare=Run 'formal-prepare' @("$PSScriptRoot/eval-minigame.ps1",'-Task','m1-collect','-Workspace',$workspace,'-Sdk',$sdk,'-Purpose','NegativeControl')
 $formal=Invoke-ManagedProcess 'pwsh' @('-NoProfile','-File',"$PSScriptRoot/eval-minigame.ps1",'-Task','m1-collect','-Workspace',$workspace,'-Action','Finish','-HumanIntervention','No') $root "$output/formal-finish.log" 600
 $result=Get-Content "$workspace/result.json" -Raw|ConvertFrom-Json
 $checker=Get-Content $result.checks.replay.output -Raw|ConvertFrom-Json
 if($formal.exitCode -ne 1 -or $result.status -cne 'failed' -or -not $result.checks.build.passed -or
    -not $result.checks.headless.passed -or $result.checks.replay.passed -or
    $result.checks.build.elapsedSeconds -le 0 -or $checker.productSha256 -cne $result.checks.build.productSha256){throw 'Formal negative-control/hash/time mismatch'}
 foreach($case in $result.checks.headless.cases){
  foreach($stage in @('Simulation','SaveRestore','Capture','Dispose')){if($null -eq $case.stageSeconds.$stage){throw 'Missing formal stage'}}
 }
 $summary.formalNegative=@{process=$formal;result=$result;checker=$checker;expected='semantic rejection';noLlm=$true}
 $summary.status='passed'
}catch{$summary.status='failed';$summary.error=$_.Exception.Message;throw}
finally{Write-ManagedJson "$output/checks.json" $summary}
'PASS: published SDK generation/build/API comparison, GPU smoke, normal scripted input/Inspect and formal negative-control stage evidence.'
