#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Measure-Process 'cpu-entry-gate' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'entry-check-inner.ps1'))
