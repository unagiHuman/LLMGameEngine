#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$game=Join-Path $root 'artifacts/bs2-b';$out=Join-Path $stage 'b';$app=Join-Path $game 'App.cs';$s=[IO.File]::ReadAllText($app);$a='st.Yaw += snap["look.x"].Value * 0.0028f;';if(-not $s.Contains($a)){throw 'logic fixture missing'};[IO.File]::WriteAllText($app,$s.Replace($a,'st.Yaw += snap["look.x"].Value * 0.0026f;'))
$project=Join-Path $game 'CoastalShallows.csproj';Measure-Process 'b2-logic-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $privateSdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
$product=Join-Path $out 'logic-tool';Measure-Process 'b2-logic-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$product,'-p:NuGetAudit=false')
$env:I2_PIPELINE_CACHE=Join-Path $out 'pipeline-cache';With-Gpu 'b2-logic-capture' {Measure-Process 'b2-logic-capture' $dotnet @((Join-Path $product 'CoastalShallows.dll'),'--package',(Join-Path $out 'budget-change/coast.dpv'),'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $out 'logic.png'),'--verbose')}
if((Get-FileHash (Join-Path $out 'logic.png')).Hash -ne (Get-FileHash (Join-Path $out 'budget-change.png')).Hash){throw 'logic image mismatch'}
