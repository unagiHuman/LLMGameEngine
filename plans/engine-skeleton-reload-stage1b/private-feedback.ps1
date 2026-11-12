#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $work 'artifacts/skeleton-reload-stage1b-sdk';$game=Join-Path $stage 'private-feedback/Game'
Measure-Process 'private-feedback-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','Feedback','-OutputDirectory',$game,'-Dotnet',$dotnet)
With-Gpu 'private-sdk-feedback' {Measure-Process 'private-feedback' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'private-feedback-inner.ps1'),'-LockToken',$token)}
