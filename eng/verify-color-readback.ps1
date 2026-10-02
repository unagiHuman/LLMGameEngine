#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/development-console/color-readback-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [switch]$SdkV2
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'verify-realtime.ps1') -OutputDirectory $OutputDirectory -ColorReadback -Gpu -SdkV2:$SdkV2
