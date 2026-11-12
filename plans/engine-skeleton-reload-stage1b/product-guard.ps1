#Requires -Version 7
. "$PSScriptRoot/common.ps1"
With-Gpu 'skeleton-product-guard' { Measure-Process 'product-guard' 'pwsh' @('-NoProfile','-File',(Join-Path $scripts 'product-guard-inner.ps1')) }
