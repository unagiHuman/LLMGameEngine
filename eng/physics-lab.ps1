#Requires -Version 7.0
# Launch the native Windows/Vulkan physics view; simulation remains Engine.Physics fixed-point.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
if('-h'-in$taskArguments-or'--help'-in$taskArguments){Write-Host 'physics lab --output <new-directory> [--scenario Ragdoll|RestingIslands|CapsuleCcd|CompoundCcd|JointCcd|Terrain|MeshCcd|QueryTriggers|KinematicPlatforms|CapsuleController|EntitySession|MutableBodies|MutableController]';exit 0}
$taskValid=$taskArguments.Count-ge2-and'--output'-cin$taskArguments
for($taskIndex=0;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){if($taskArguments[$taskIndex]-cnotin@('--output','--scenario')-or$taskIndex+1-ge$taskArguments.Count){$taskValid=$false;break}}
if(-not$taskValid){throw 'Usage: physics lab --output <new-directory> [--scenario Ragdoll|RestingIslands|CapsuleCcd|CompoundCcd|JointCcd|Terrain|MeshCcd|QueryTriggers|KinematicPlatforms|CapsuleController|EntitySession|MutableBodies|MutableController]'}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
try{
    . (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
    $taskShaderBuilt=Get-EngineP6ShaderProduct -Root $taskRoot
    $taskShaders=$taskShaderBuilt.Products
    $taskProject=Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj'
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskBuilt=Get-EngineCliProduct $taskRoot $taskProject 'physics-lab' 'Engine.Physics.Lab'
    $taskProduct=$taskBuilt.Products
    # Rendering path is deliberately visible; preparation helpers remain hidden.
    & $taskDotnet (Join-Path $taskProduct 'Engine.Physics.Lab.dll') --show --shaders (Join-Path $taskShaders 'a') @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
