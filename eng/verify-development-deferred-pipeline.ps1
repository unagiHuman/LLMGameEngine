#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [switch]$SdkV2,[switch]$SdkOnly,
    [string]$ConsoleDirectory,[Alias('Input')][string]$InputFile
)
# Use the production Console/Runner integration and its existing resource/wire receipts.
# The Deferred switch selects the bounded owned DPV5 and same-G-buffer diagnostic contract.
& (Join-Path $PSScriptRoot 'verify-development-screen-pipeline.ps1') @PSBoundParameters -Deferred
