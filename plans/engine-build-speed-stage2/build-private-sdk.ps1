#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';Set-Location -LiteralPath $work
With-Gpu 'private-sdk' {Measure-Process 'private-sdk' 'pwsh' @('-NoProfile','-File','eng/engine.ps1','sdk','build','--output',(Join-Path $work 'artifacts/build-speed-stage2-sdk'))}
