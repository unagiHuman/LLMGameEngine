#Requires -Version 7
. "$PSScriptRoot/common.ps1"
With-Gpu 'skeleton-private-fixture' {
 Measure-Process 'fixture' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'fixture-inner.ps1'))
}
