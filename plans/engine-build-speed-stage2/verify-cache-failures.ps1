#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$tool=Join-Path $stage 'tool-build-products/bin/Engine.Rendering.WebGpu.Tool/release/Engine.Rendering.WebGpu.Tool.dll';$cookroot=Join-Path $sdk 'tools/surface-cook/root';$shaders=Join-Path $sdk 'shaders';$compiler=Join-Path $cookroot '.tools/slang-2026.19/bin/slangc.exe';$authoringDir=Join-Path $root 'artifacts/engine-build-speed/stage1/new-run/shader.render.work/authoring'
$before=(Get-FileHash (Join-Path $stage 'surface-warm/reload.json')).Hash
$badCache=Join-Path $stage 'corrupt-cache';Copy-Item -LiteralPath (Join-Path $stage 'native-cache') -Destination $badCache -Recurse
$file=Get-ChildItem (Join-Path $badCache 'native') -Recurse -Filter '*.spv' -File | Select-Object -First 1;if(-not $file){throw 'cache fixture missing'};$bytes=[IO.File]::ReadAllBytes($file.FullName);$bytes[$bytes.Length-1]=$bytes[$bytes.Length-1] -bxor 1;[IO.File]::WriteAllBytes($file.FullName,$bytes)
With-Gpu 'surface-corrupt' {Measure-Process 'surface-corrupt' $dotnet @($tool,'surface-game',$cookroot,$shaders,(Join-Path $stage 'surface-corrupt'),$compiler,(Join-Path $authoringDir 'plan.json'),(Join-Path $authoringDir 'scene.json'),'-',$badCache,'2097152')}
$failure='';try{With-Gpu 'surface-invalid-budget' {Measure-Process 'surface-invalid-budget' $dotnet @($tool,'surface-game',$cookroot,$shaders,(Join-Path $stage 'surface-invalid-budget'),$compiler,(Join-Path $authoringDir 'plan.json'),(Join-Path $authoringDir 'scene.json'),'-',(Join-Path $stage 'native-cache'),'1')}}catch{$failure=$_.Exception.Message}
$log=Get-Content (Join-Path $stage 'surface-invalid-budget.log') -Raw
if(-not $failure -or $log -notmatch 'AUTHORING_CACHE_BUDGET_POLICY' -or (Test-Path (Join-Path $stage 'surface-invalid-budget')) -or $before -ne (Get-FileHash (Join-Path $stage 'surface-warm/reload.json')).Hash){throw 'budget rejection or old generation preservation failed'}
$corruptLog=Get-Content (Join-Path $stage 'surface-corrupt.log') -Raw;if($corruptLog -notmatch 'rejected=1' -or $corruptLog -notmatch 'AUTHORING_PERSISTENT_CACHE_HASH'){throw 'corrupt cache not rejected'}
[ordered]@{budgetRejected=$true;corruptRejected=$true;oldGenerationHash=$before}|ConvertTo-Json|Set-Content (Join-Path $stage 'failure-check.json')
