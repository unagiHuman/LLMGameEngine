#Requires -Version 7.0
. "$PSScriptRoot/common.ps1"
Set-Location -LiteralPath $work
With-Gpu 'baseline-skeleton' {
 Measure-Process 'baseline-skeleton' 'pwsh' @('-NoProfile','-File',(Join-Path $work 'eng/verify-game-skeleton.ps1'),'-Sdk',$sdk,'-OutputDirectory',(Join-Path $stage 'baseline'))
}
