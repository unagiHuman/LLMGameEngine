#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/development-console/request-buffers-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [switch]$Gpu,
    [switch]$SdkV2
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'verify-realtime.ps1') -OutputDirectory $OutputDirectory -RequestBuffers -Gpu:$Gpu -SdkV2:$SdkV2
