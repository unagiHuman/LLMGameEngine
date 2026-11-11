#Requires -Version 7
. "$PSScriptRoot/common.ps1"
With-Gpu 'new-slang-trace' {Measure-Process 'new-slang-trace' 'pwsh' @('-NoProfile','-File',(Join-Path $stage 'trace-new-slang.ps1'))}
