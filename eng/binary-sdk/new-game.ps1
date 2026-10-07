#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development')][string]$Template,
      [Parameter(Mandatory)][string]$Name,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --binarySdk $sdk --template (Join-Path $sdk ('templates/'+$Template)) --name $Name --output ([IO.Path]::GetFullPath($OutputDirectory))
exit $LASTEXITCODE
