#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$UpdatedPipeline,
    [Parameter(Mandatory)][string]$BaselineProbeFile,
    [Parameter(Mandatory)][string]$ProbeFile,
    [Parameter(Mandatory)][string]$BaselineVisibilityFile,
    [Parameter(Mandatory)][string]$VisibilityFile,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [switch]$SdkV2,[switch]$SdkOnly,
    [string]$ConsoleDirectory,[Alias('Input')][string]$InputFile
)
$ErrorActionPreference='Stop'
# Share the same preparation and teardown verification; the explicit pair selects TPB2 only.
& (Join-Path $PSScriptRoot 'verify-development-probe-pipeline.ps1') @PSBoundParameters
