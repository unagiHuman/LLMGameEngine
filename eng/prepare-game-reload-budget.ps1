[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$taskRun=$taskReport.runs|Where-Object runtime -CEQ 'Wasm'
if(Test-Path -LiteralPath $OutputDirectory){throw 'Output exists'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskInput=Join-Path $OutputDirectory 'authoring';$null=[IO.Directory]::CreateDirectory($taskInput)
$taskPlan=Get-Content -LiteralPath (Join-Path $taskRun.rebuiltProduct 'render/plan.json') -Raw|ConvertFrom-Json;$taskPlan.shadows[0].declaration.size=2048
$taskPlan|ConvertTo-Json -Depth 100 -Compress|Set-Content -LiteralPath (Join-Path $taskInput 'plan.json') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $taskRun.rebuiltProduct 'render/scene.json') -Destination $taskInput
& pwsh -NoProfile -File (Join-Path $taskReport.sdk 'cook-game.ps1') -Project $taskRun.game -AuthoringDirectory $taskInput -OutputDirectory (Join-Path $OutputDirectory 'products') -Dotnet (Join-Path $taskRoot '.tools/dotnet/dotnet.exe')
if($LASTEXITCODE-ne0){throw 'Budget fixture Cook failed'}
foreach($taskProduct in @($taskRun.product,$taskRun.rebuiltProduct)){
    $taskTarget=Join-Path $taskProduct 'site/reloads/budget';if(Test-Path -LiteralPath $taskTarget){throw 'Budget fixture target exists'}
    Copy-Item -LiteralPath (Join-Path $OutputDirectory 'products') -Destination $taskTarget -Recurse
}
[ordered]@{status='prepared';mapSize=2048;scope='Valid public Plan cooked by the source-free SDK; expected to exceed simultaneous generations at the selected render target and be rejected before allocation.'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
