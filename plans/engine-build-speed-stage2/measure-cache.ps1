#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$tool=Join-Path $stage 'tool-build-products/bin/Engine.Rendering.WebGpu.Tool/release/Engine.Rendering.WebGpu.Tool.dll'
$cookroot=Join-Path $sdk 'tools/surface-cook/root';$shaders=Join-Path $sdk 'shaders';$compiler=Join-Path $cookroot '.tools/slang-2026.19/bin/slangc.exe'
$authoringDir=Join-Path $root 'artifacts/engine-build-speed/stage1/new-run/shader.render.work/authoring'
$cache=Join-Path $stage 'native-cache';$env:DOTNET_CLI_HOME=Join-Path $root 'artifacts/worktrees/engine-iteration/.cache/dotnet-home'
foreach($case in @('cold','warm')){
 $out=Join-Path $stage "surface-$case"
 With-Gpu "surface-$case" {Measure-Process "surface-$case" $dotnet @($tool,'surface-game',$cookroot,$shaders,$out,$compiler,(Join-Path $authoringDir 'plan.json'),(Join-Path $authoringDir 'scene.json'),'-',$cache,'2097152')}
}
$left=Join-Path $stage 'surface-cold';$right=Join-Path $stage 'surface-warm';$bad=@();$files=@(Get-ChildItem $left -Recurse -File)
foreach($f in $files){$rel=[IO.Path]::GetRelativePath($left,$f.FullName);$other=Join-Path $right $rel;if(!(Test-Path $other) -or (Get-FileHash $f.FullName).Hash -ne (Get-FileHash $other).Hash){$bad+=$rel}}
if($bad.Count -or $files.Count -ne @(Get-ChildItem $right -Recurse -File).Count){throw ('SURFACE_MISMATCH '+($bad -join ','))}
[ordered]@{files=$files.Count;mismatches=$bad}|ConvertTo-Json|Set-Content (Join-Path $stage 'surface-comparison.json')
