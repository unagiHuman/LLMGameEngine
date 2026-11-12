#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'cpu-fixture/ProbeCpu'
Measure-Process 'fixture-session' 'pwsh' @('-NoProfile','-File',"$fixture/invoke-verified-sdk.ps1",'-Project',$game,'-Script',"$scripts/fixture-session-inner.ps1",'-Dotnet',$dotnet)
