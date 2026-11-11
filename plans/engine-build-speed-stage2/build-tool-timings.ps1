#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';Set-Location -LiteralPath $work
Measure-Process 'tool-build-timings' $dotnet @('build','src/Engine.Rendering.WebGpu.Tool/Engine.Rendering.WebGpu.Tool.csproj','-c','Release','--artifacts-path',(Join-Path $stage 'tool-timings-products'),'-p:PublishAot=false','-p:NuGetAudit=false','-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetLockFilePath=packages.webgpu-cook.lock.json','-p:RestoreLockedMode=true')
