#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';Set-Location -LiteralPath $work
Measure-Process 'verify-reuse' 'pwsh' @('-NoProfile','-File','eng/verify-sdk-iteration-reuse.ps1','-ToolDirectory',(Join-Path $stage 'tool-timings-products/bin/Engine.Rendering.WebGpu.Tool/release'),'-OutputDirectory',(Join-Path $stage 'reuse-test'),'-Dotnet',$dotnet)
