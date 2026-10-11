#Requires -Version 7.0
# GPU-free authoring/Target checks. Only Engine.Rendering is loaded by this tool.
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskSearch = $taskRoot
while (-not (Test-Path -LiteralPath $taskDotnet -PathType Leaf) -and $taskSearch) {
    $taskSearch = [IO.Path]::GetDirectoryName($taskSearch)
    if ($taskSearch) { $taskDotnet = Join-Path $taskSearch '.tools/dotnet/dotnet.exe' }
}
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $taskSearch '.cache/nuget/packages' }
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
try {
    if (-not (Test-Path -LiteralPath $taskDotnet -PathType Leaf)) { throw 'Fixed .NET SDK missing. Run eng/engine.ps1 sdk setup.' }
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskProduct = (Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.TargetTool/Engine.Rendering.TargetTool.csproj' 'render-target-tool' 'Engine.Rendering.TargetTool' -Dotnet $taskDotnet -SingleProcess).Products
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.TargetTool.dll') @args
    exit $LASTEXITCODE
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
