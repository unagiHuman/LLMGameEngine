#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskLock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json
$taskSdkRoot = Join-Path $taskRoot '.tools/dotnet'
$taskDotnet = Join-Path $taskSdkRoot 'dotnet.exe'
if (Test-Path -LiteralPath $taskDotnet) {
    $taskInstalledVersion = & $taskDotnet --version
    if ($LASTEXITCODE -eq 0 -and $taskInstalledVersion -eq $taskLock.sdk.version) {
        Write-Output ('SDK already available: ' + $taskInstalledVersion)
        exit 0
    }
    throw 'The local SDK does not match the lock. Use a separate empty SDK directory.'
}

$taskDownloadRoot = Join-Path $taskRoot '.tools/downloads'
New-Item -ItemType Directory -Path $taskDownloadRoot -Force | Out-Null
$taskArchive = Join-Path $taskDownloadRoot ('dotnet-sdk-' + $taskLock.sdk.version + '-win-x64.zip')
if (-not (Test-Path -LiteralPath $taskArchive)) {
    Write-Output ('Downloading official SDK ' + $taskLock.sdk.version)
    Invoke-WebRequest -Uri $taskLock.sdk.downloadUrl -OutFile $taskArchive
}
$taskHash = (Get-FileHash -LiteralPath $taskArchive -Algorithm SHA512).Hash
if ($taskHash -ine $taskLock.sdk.sha512) {
    throw 'SDK archive SHA512 does not match official release metadata. Extraction was stopped.'
}
Write-Output 'SDK archive SHA512 verified.'
New-Item -ItemType Directory -Path $taskSdkRoot -Force | Out-Null
Expand-Archive -LiteralPath $taskArchive -DestinationPath $taskSdkRoot
Push-Location $taskRoot
try {
    & $taskDotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'The installed SDK failed to start.' }
} finally {
    Pop-Location
}
