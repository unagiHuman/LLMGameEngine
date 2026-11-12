#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Set-Location $work
$output=Join-Path $work 'artifacts/skeleton-reload-stage1b-sdk'
With-Gpu 'skeleton-private-sdk-export' {
 Measure-Process 'private-sdk-export' 'pwsh' @('-NoProfile','-File','eng/engine.ps1','sdk','build','--output',$output)
}
