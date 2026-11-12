#Requires -Version 7
param([string]$Suffix='v2')
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage "dev-compile-$Suffix/Game"
Measure-Process "dev-compile-$Suffix-generate" 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','SpeedProof','-OutputDirectory',$game,'-Dotnet',$dotnet)
$json=ConvertTo-Json -InputObject @('-Suffix',$Suffix) -Compress
Measure-Process "dev-compile-$Suffix-session" 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'invoke-verified-sdk.ps1'),'-Project',$game,'-Script',(Join-Path $scripts 'dev-compile-inner.ps1'),'-ScriptArgumentsJson',$json,'-Dotnet',$dotnet)
