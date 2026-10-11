#Requires -Version 7.0
# GPU-free authoring/Target checks. Only Engine.Rendering is loaded by this tool.
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
try {
    $taskDotnet = Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe'
    Set-WebGpuBuildHostEnvironment $taskRoot
    if ($IsLinux) {
        $taskProject = Join-Path $taskRoot 'src/Engine.Rendering.TargetTool/Engine.Rendering.TargetTool.csproj'
        $taskArtifacts = Join-Path $taskRoot '.cache/render-target-linux-build'
        $taskBuild = @('build', $taskProject, '-c', 'Release', '--artifacts-path', $taskArtifacts, '-p:PublishAot=false', '-m:1', '-nr:false', '-p:UseSharedCompilation=false', '-v', 'minimal')
        $taskBuild += @(Get-WebGpuPortableBuildArguments $taskRoot $taskProject)
        & $taskDotnet @taskBuild
        if ($LASTEXITCODE -ne 0) { throw 'Rendering Target tool build failed.' }
        $taskProduct = Join-Path $taskArtifacts 'bin/Engine.Rendering.TargetTool/release'
    } else {
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskProduct = (Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.TargetTool/Engine.Rendering.TargetTool.csproj' 'render-target-tool' 'Engine.Rendering.TargetTool' -Dotnet $taskDotnet -SingleProcess).Products
    }
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.TargetTool.dll') @args
    exit $LASTEXITCODE
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
