#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage 'cpu/SkeletonNext'
foreach($name in @('Program.cs','GameShell.cs')){Copy-Item -LiteralPath (Join-Path $work "assets/templates/game-skeleton/$name.template") -Destination (Join-Path $game $name) -Force}
Measure-Process 'cpu-debug-build' $dotnet @('build',(Join-Path $game 'SkeletonNext.csproj'),'-c','Debug','-r','win-x64','--no-restore','-o',(Join-Path $stage 'cpu/debug-product'),'-m:1','-nr:false','-p:UseSharedCompilation=false')
Measure-Process 'cpu-debug-selftest' $dotnet @((Join-Path $stage 'cpu/debug-product/SkeletonNext.dll'),'--self-test')
