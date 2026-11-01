#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [ValidateSet('Beach','Shore','Offshore','Runup')][string]$View = 'Beach',
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
# Run in the supplied .NET product so PowerShell's bundled Roslyn cannot replace engine dependencies.
$tidalRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$tidalProduct = (Resolve-Path -LiteralPath $ProductDirectory).Path
$tidalManifestName = switch ($View) {
    'Shore' { 'live-shore.json' }
    'Offshore' { 'live-offshore.json' }
    'Runup' { 'live-runup.json' }
    default { 'live-source.json' }
}
if (-not $OutputPath) {
    $OutputPath = Join-Path $tidalRoot ('artifacts/tidal-cove/waves-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff') + '.json')
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $OutputPath) { throw 'Choose a new output path.' }
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $tidalRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $tidalRoot '.cache/nuget/packages'
& (Join-Path $tidalRoot '.tools/dotnet/dotnet.exe') (Join-Path $tidalProduct 'Engine.GraphicsShowcase.Live.dll') graphics-showcase --inspect-source --engine-root $tidalRoot --live-source (Join-Path $PSScriptRoot $tidalManifestName) --output $OutputPath | Out-Null
if ($LASTEXITCODE -ne 0) { if (Test-Path -LiteralPath $OutputPath) { Get-Content -LiteralPath $OutputPath -Raw }; exit $LASTEXITCODE }
Get-Content -LiteralPath $OutputPath -Raw
