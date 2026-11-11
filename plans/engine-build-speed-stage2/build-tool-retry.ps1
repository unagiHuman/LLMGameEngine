#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';Set-Location -LiteralPath $work
$out=Join-Path $stage 'tool-build-products'
Measure-Process 'tool-build-retry' $dotnet @('build','src/Engine.Rendering.WebGpu.Tool/Engine.Rendering.WebGpu.Tool.csproj','-c','Release','--artifacts-path',$out,'-p:PublishAot=false','-p:NuGetAudit=false','-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetLockFilePath=packages.webgpu-cook.lock.json','-p:RestoreLockedMode=true')
