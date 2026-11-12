#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Measure-Process 'sdk-session-stdin' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'stdin-controller.ps1'))
