#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'integration/Game'
Measure-Process 'integration-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','Game','-OutputDirectory',$game,'-Dotnet',$dotnet)
With-Gpu 'skeleton-swap-integration' { Measure-Process 'integration' 'pwsh' @('-NoProfile','-File',"$scripts/integration-inner.ps1",'-LockToken',$token) }
