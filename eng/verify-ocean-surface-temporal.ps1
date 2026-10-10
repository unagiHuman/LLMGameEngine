#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ShaderDirectory,
    [switch]$CpuOnly
)
$ErrorActionPreference = 'Stop'
$temporalRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$temporalProduct = [IO.Path]::GetFullPath($ProductDirectory)
$temporalOutput = [IO.Path]::GetFullPath($OutputDirectory)
$temporalChecker = Join-Path $temporalProduct 'OceanSurfaceTemporalChecks.dll'
if (-not (Test-Path -LiteralPath $temporalChecker -PathType Leaf)) { throw 'Supply the focused temporal checker product.' }
if (Test-Path -LiteralPath $temporalOutput) { throw 'Choose a new output directory.' }
if (-not $CpuOnly -and -not $ShaderDirectory) { throw 'GPU verification requires the explicit fixed ShaderDirectory.' }
$temporalShaders = if ($ShaderDirectory) { [IO.Path]::GetFullPath($ShaderDirectory) } else { $temporalRoot }
if (-not $CpuOnly -and -not (Test-Path -LiteralPath (Join-Path $temporalShaders 'forward.vert.spv') -PathType Leaf)) {
    throw 'The supplied fixed ShaderDirectory is incomplete.'
}
# This entry executes the supplied frozen product. It never rebuilds the workspace or old suites.
& (Join-Path $temporalRoot '.tools/dotnet/dotnet.exe') $temporalChecker $temporalRoot $temporalShaders $temporalOutput $(if ($CpuOnly) { 'false' } else { 'true' })
exit $LASTEXITCODE
