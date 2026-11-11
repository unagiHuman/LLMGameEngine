#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$game=Join-Path $root 'artifacts/bs2-b';$out=Join-Path $stage 'b';$project=Join-Path $game 'CoastalShallows.csproj';$recipe=Join-Path $game 'SurfaceRecipe.cs'
$s=[IO.File]::ReadAllText($recipe);$a='near ? 0.203f : 1.5f';if(-not $s.Contains($a)){throw 'shader fixture missing'};[IO.File]::WriteAllText($recipe,$s.Replace($a,'near ? 0.204f : 1.5f'))
Measure-Process 'b2-change-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $privateSdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
$product=Join-Path $out 'changed-tool';Measure-Process 'b2-change-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$product,'-p:NuGetAudit=false')
$exe=Join-Path $product 'CoastalShallows.dll';$env:I2_PIPELINE_CACHE=Join-Path $out 'pipeline-cache'
foreach($kind in @('default','budget')){$env:COAST_SLANG_CACHE=Join-Path $out "$kind-cache";if($kind -eq 'budget'){$env:B_SHADER_CACHE_FILE_BYTES='2097152'}else{Remove-Item Env:B_SHADER_CACHE_FILE_BYTES -ErrorAction SilentlyContinue};$name="b2-$kind-change";With-Gpu $name {Measure-Process $name $dotnet @($exe,'--cook',$privateSdk,(Join-Path $out "$kind-change/coast.dpv"))}}
$a=Get-FileHash (Join-Path $out 'default-change/coast.dpv');$b=Get-FileHash (Join-Path $out 'budget-change/coast.dpv');if($a.Hash -ne $b.Hash){throw 'changed package mismatch'}
foreach($kind in @('default','budget')){$name="b2-$kind-change-capture";With-Gpu $name {Measure-Process $name $dotnet @($exe,'--package',(Join-Path $out "$kind-change/coast.dpv"),'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $out "$kind-change.png"),'--verbose')}}
if((Get-FileHash (Join-Path $out 'default-change.png')).Hash -ne (Get-FileHash (Join-Path $out 'budget-change.png')).Hash){throw 'changed image mismatch'}
