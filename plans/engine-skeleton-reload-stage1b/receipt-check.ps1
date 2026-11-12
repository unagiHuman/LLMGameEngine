#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage 'state-proof/Game'
Measure-Process 'sdk-session-receipt' 'pwsh' @('-NoProfile','-File',"$sdk/invoke-verified-sdk.ps1",'-Project',$game,'-Script',"$scripts/receipt-inner.ps1",'-Dotnet',$dotnet)
