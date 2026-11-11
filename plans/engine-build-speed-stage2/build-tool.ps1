#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$work=Join-Path $root 'artifacts/worktrees/engine-iteration'
Set-Location -LiteralPath $work
Measure-Process 'tool-restore' $dotnet @('restore','src/Engine.Rendering.WebGpu.Tool/Engine.Rendering.WebGpu.Tool.csproj','--locked-mode','-p:NuGetAudit=false')
Measure-Process 'tool-build' $dotnet @('build','src/Engine.Rendering.WebGpu.Tool/Engine.Rendering.WebGpu.Tool.csproj','-c','Release','--no-restore','-p:NuGetAudit=false')
