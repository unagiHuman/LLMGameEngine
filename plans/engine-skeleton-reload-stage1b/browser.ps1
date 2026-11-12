#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $stage 'sdk-fixture'
Set-Location $work
$game=Join-Path $stage 'browser/BrowserCheck'
Measure-Process 'browser-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Template','browser-surface','-Name','BrowserCheck','-OutputDirectory',$game,'-Dotnet',$dotnet)
With-Gpu 'browser-reload' {
 Measure-Process 'browser-reload' 'pwsh' @('-NoProfile','-File',"$scripts/browser-inner.ps1")
}
