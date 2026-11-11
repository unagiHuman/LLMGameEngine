#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $root 'artifacts/bs1-b';$recipe=Join-Path $game 'SurfaceRecipe.cs';$s=[IO.File]::ReadAllText($recipe);$a='near ? 0.202f : 1.5f';if(-not $s.Contains($a)){throw 'shader fixture mismatch'};[IO.File]::WriteAllText($recipe,$s.Replace($a,'near ? 0.203f : 1.5f'))
$env:COAST_SLANG_CACHE=Join-Path $stage 'b-run/shader-cache';$out=Join-Path $stage 'b-run/diagnostic-changed';$project=Join-Path $game 'CoastalShallows.csproj'
Measure-Process 'b-change-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$out,'-p:NuGetAudit=false')
With-Gpu 'b-change-cook' {Measure-Process 'b-change-cook' $dotnet @((Join-Path $out 'CoastalShallows.dll'),'--cook',$sdk,(Join-Path $stage 'b-run/diagnostic-changed-cook/coast.dpv'))}
