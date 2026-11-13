#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$FullValidationScript,[string]$Dotnet)
$ErrorActionPreference='Stop'
$product=[IO.Path]::GetFullPath($ProductDirectory);$adapter=[IO.Path]::GetFullPath($FullValidationScript)
if(-not [IO.Directory]::Exists($product)){throw 'DISTRIBUTION_PRODUCT_REQUIRED'}
if(-not [IO.File]::Exists($adapter) -or [IO.Path]::GetExtension($adapter) -ine '.ps1'){throw 'DISTRIBUTION_FULL_CHECK_REQUIRED'}
. (Join-Path $PSScriptRoot 'dotnet-host.ps1')
$dotnet=if($PSBoundParameters.ContainsKey('Dotnet')){Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot -ExplicitPath $Dotnet}else{Resolve-BinarySdkDotnet -SdkRoot $PSScriptRoot}
$generator=Join-Path $PSScriptRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'
function Confirm-ReleasableShaders {
    & $dotnet $generator --verify-release-shaders $product
    if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: product Shader scan failed.'}
}
Confirm-ReleasableShaders
& pwsh -NoProfile -File $adapter -ProductDirectory $product
if($LASTEXITCODE -ne 0){throw 'DISTRIBUTION_FULL_CHECK_FAILED'}
Confirm-ReleasableShaders
Write-Output ('Game full verification passed: '+$product)
