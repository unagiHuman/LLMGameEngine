#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$game=Join-Path $root 'artifacts/bs2-new';$authoring=Join-Path $stage 'new-run/shader.render.work/authoring';$before=(Get-FileHash (Join-Path $stage 'new-run/shader.render/reload.json')).Hash
$failure='';try{With-Gpu 'sdk-invalid-budget' {Measure-Process 'sdk-invalid-budget' 'pwsh' @('-NoProfile','-File',(Join-Path $privateSdk 'cook-game.ps1'),'-Project',$game,'-OutputDirectory',(Join-Path $stage 'sdk-invalid-budget'),'-AuthoringDirectory',$authoring,'-Dotnet',$dotnet,'-ShaderCacheFileBytes','1')}}catch{$failure=$_.Exception.Message}
$log=Get-Content (Join-Path $stage 'sdk-invalid-budget.log') -Raw;if(-not $failure -or $log -notmatch 'AUTHORING_CACHE_BUDGET_POLICY' -or (Test-Path (Join-Path $stage 'sdk-invalid-budget')) -or $before -ne (Get-FileHash (Join-Path $stage 'new-run/shader.render/reload.json')).Hash){throw 'SDK budget rejection or old generation preservation failed'}
@{budgetRejected=$true;oldGenerationHash=$before}|ConvertTo-Json|Set-Content (Join-Path $stage 'sdk-budget-rejection.json')
