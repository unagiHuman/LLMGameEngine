#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/development-console/preview-buffers-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [switch]$Gpu,
    [switch]$SdkV2,
    [switch]$MetadataOnly
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'verify-realtime.ps1') -OutputDirectory $OutputDirectory -Buffers -Gpu:$Gpu -SdkV2:$SdkV2 -MetadataOnly:$MetadataOnly
