#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Gpu,[switch]$Smoke,[string]$Script,[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[string]$SelfCheckScript)
$ErrorActionPreference='Stop'
$manifest=Get-Content (Join-Path $PSScriptRoot 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
$sdk=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot $manifest.binarySdk.sdkRoot))
& pwsh -NoProfile -File (Join-Path $sdk 'check-game.ps1') -Project $PSScriptRoot @PSBoundParameters
exit $LASTEXITCODE