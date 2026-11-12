#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Measure-Process 'fixture-negative' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'fixture-negative-inner.ps1'))
