#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Set-Location $work
$game=Join-Path $stage 'cpu/SkeletonCpu'
$source=Join-Path $game 'GameRules.cs'
$project=Join-Path $game 'SkeletonCpu.csproj'
# Comparison only: these direct compiler outputs have no game-product receipt and are not release products.
foreach($case in @(@{name='compiler-isolated';shared='false';reuse='false'},@{name='compiler-server-1';shared='true';reuse='true'},@{name='compiler-server-2';shared='true';reuse='true'})){
 Add-Content -LiteralPath $source -Value ('// '+$case.name)
 $output=Join-Path $stage ('compiler/'+$case.name)
 Measure-Process $case.name $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$output,'-m:1',('-nr:'+$case.reuse),('-p:UseSharedCompilation='+$case.shared))
}
