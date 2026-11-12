#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'cpu-fixture/ProbeCpu'
Measure-Process 'fixture-cpu-generate' 'pwsh' @('-NoProfile','-File',"$fixture/new-game.ps1",'-Name','ProbeCpu','-OutputDirectory',$game,'-Dotnet',$dotnet)
Measure-Process 'fixture-dev-preflight' 'pwsh' @('-NoProfile','-File',"$fixture/build-game.ps1",'-Project',$game,'-OutputDirectory',(Join-Path $stage 'cpu-fixture/prebuild'),'-Dotnet',$dotnet,'-Development')
